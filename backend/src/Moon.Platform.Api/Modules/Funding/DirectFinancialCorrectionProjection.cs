using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record AppliedFinancialCorrection(CorrectionBaseline Baseline, long CorrectedAmountRial,
    Guid RequestAuditId, Guid ApprovalAuditId);

public sealed record CorrectedProjectAmounts(Guid ProjectId, Guid OrganizationId,
    decimal OriginalReceiptsRial, decimal OriginalPayoutsRial, decimal CorrectedReceiptsRial,
    decimal CorrectedPayoutsRial, IReadOnlyList<AppliedFinancialCorrection> Corrections)
{
    public decimal CorrectedReceiptLessPayoutRial => CorrectedReceiptsRial - CorrectedPayoutsRial;
}

public sealed record FinancialCorrectionProjectionResult(string Code, CorrectedProjectAmounts? Amounts = null);

public sealed class DirectFinancialCorrectionProjection(MoonDbContext db)
{
    private const string CorrectionSubject = "direct_financial_correction";

    // This accounting view covers direct receipts and execution payouts. It
    // conveys no cash availability or authority to start, pay or settle a project.
    public async Task<FinancialCorrectionProjectionResult> ReadAsync(Guid projectId, Guid organizationId,
        CancellationToken ct = default)
    {
        if (projectId == Guid.Empty || organizationId == Guid.Empty)
            return new("invalid_correction_projection");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var result = await ReadLockedAsync(db, projectId, organizationId, ct);
        if (result.Amounts is not null)
            await transaction.CommitAsync(ct);
        return result;
    }

    internal static async Task<FinancialCorrectionProjectionResult> ReadLockedAsync(MoonDbContext db,
        Guid projectId, Guid organizationId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            return new("transaction_required");
        var receiving = await db.ProjectReceivingOrganizations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (receiving is null || receiving.RegisteredOrganizationId != organizationId)
            return new("correction_projection_scope_changed");

        var projectKey = projectId.ToString("D");
        var organizationKey = organizationId.ToString("D");
        var correctionRows = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey
            && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction))
            .OrderBy(x => x.SubjectId).ToListAsync(ct);
        if (correctionRows.Select(x => x.CorrelationId).Distinct(StringComparer.Ordinal).Count() != correctionRows.Count
            || correctionRows.Any(x => x.SubjectType != CorrectionSubject || x.OrganizationId != organizationKey
                || !DirectFinancialCorrection.Evidence(x.ActorSubject) || !Guid.TryParseExact(x.CorrelationId, "D", out var id)
                || id == Guid.Empty))
            return new("correction_projection_history_invalid");

        var applications = new List<AppliedFinancialCorrection>();
        foreach (var group in correctionRows.GroupBy(x => x.SubjectId, StringComparer.Ordinal))
        {
            var rows = group.ToArray();
            var requests = rows.Where(x => x.Action == DirectFinancialCorrection.RequestAction).ToArray();
            var approvals = rows.Where(x => x.Action == DirectFinancialCorrection.ApprovalAction).ToArray();
            if (requests.Length != 1 || approvals.Length > 1)
                return new("correction_projection_history_invalid");

            var requestEvent = requests[0];
            var request = Read<FinancialCorrectionRequestRecord>(requestEvent);
            if (request?.Baseline?.Target is not { } target || !DirectFinancialCorrection.Valid(target)
                || target.ProjectId != projectId || target.OrganizationId != organizationId
                || group.Key != DirectFinancialCorrection.Scope(target) || request.EvidenceId == Guid.Empty
                || !DirectFinancialCorrection.Evidence(request.EvidenceRef) || string.IsNullOrWhiteSpace(request.Reason)
                || request.Reason.Length > 4000 || request.CorrectedAmountRial < 0
                || request.CorrectedAmountRial == request.Baseline.OriginalAmountRial)
                return new("correction_projection_history_invalid");

            var original = await DirectFinancialCorrection.ReadOriginalAsync(db, target, ct);
            if (original is null || original != request.Baseline)
                return new("correction_projection_baseline_changed");

            if (approvals.Length == 0)
                return new("correction_approval_pending");

            var approvalEvent = approvals[0];
            var approval = Read<FinancialCorrectionApprovalRecord>(approvalEvent);
            if (approval is null || approval.RequestAuditId != requestEvent.Id || approval.Request != request
                || !DirectFinancialCorrection.Evidence(approval.EvidenceRef) || approvalEvent.ActorSubject == requestEvent.ActorSubject
                || approvalEvent.OccurredAtUtc < requestEvent.OccurredAtUtc)
                return new("correction_projection_history_invalid");

            applications.Add(new(original, request.CorrectedAmountRial, requestEvent.Id, approvalEvent.Id));
        }

        var receipts = await db.DirectFundingReceipts.AsNoTracking().Where(x => x.ProjectId == projectId).ToListAsync(ct);
        if (receipts.Any(x => x.OrganizationId != organizationId || x.AssociationId != receiving.AssociationId
            || x.AmountRial <= 0)
            || await db.FundingCommitments.AsNoTracking().AnyAsync(x => x.ProjectId == projectId, ct)
            || await db.Set<ExecutionDisbursement>().AsNoTracking().AnyAsync(x => x.ProjectId == projectId, ct))
            return new("correction_projection_history_invalid");

        var payoutRows = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey
            && x.Action == DirectExecutionPayments.PaymentAction).ToListAsync(ct);
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);
        decimal originalPayouts = 0;
        foreach (var row in payoutRows)
        {
            var payout = Read<RecordedExecutionPayment>(row);
            if (payout?.Identity is not { } identity || identity.ProjectId != projectId || identity.OrganizationId != organizationId
                || identity.AssociationId != receiving.AssociationId || row.OrganizationId != organizationKey
                || row.SubjectType != "execution_bank_transaction" || payout.TransactionFingerprint != row.SubjectId
                || !ApprovedReportingBoundary.ValidDigest(row.SubjectId) || !fingerprints.Add(row.SubjectId)
                || payout.AmountRial <= 0)
                return new("correction_projection_history_invalid");

            originalPayouts += payout.AmountRial;
        }

        var originalReceipts = receipts.Sum(x => (decimal)x.AmountRial);
        decimal correctedReceipts = originalReceipts;
        decimal correctedPayouts = originalPayouts;
        foreach (var application in applications)
        {
            var delta = (decimal)application.CorrectedAmountRial - application.Baseline.OriginalAmountRial;
            if (application.Baseline.Target.Kind == DirectFinancialCorrection.Receipt)
                correctedReceipts += delta;
            else
                correctedPayouts += delta;
        }

        return new("projected", new(projectId, organizationId, originalReceipts, originalPayouts,
            correctedReceipts, correctedPayouts, applications.AsReadOnly()));
    }

    private static T? Read<T>(AuditEvent row) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(row.AfterJson ?? "null"); }
        catch (JsonException) { return null; }
    }
}
