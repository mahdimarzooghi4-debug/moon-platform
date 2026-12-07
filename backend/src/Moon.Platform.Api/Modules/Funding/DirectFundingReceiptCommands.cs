using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record RecordDirectReceiptCommand(Guid ProjectId,Guid OrganizationId,Guid ExpectedVersionId,
    Guid ExpectedAssociationId,Guid EvidenceId,Guid CommandId);
public sealed record VerifiedDirectReceipt(Guid EvidenceId,Guid ProjectId,Guid OrganizationId,Guid ProjectVersionId,
    Guid AssociationId,Guid AccountRef,Guid AccountVerificationEventId,Guid ContributorRef,string ContributorKind,
    long AmountRial,DateTimeOffset ReceivedAtUtc,string TransactionFingerprint,string EvidenceRef,
    string ReconciliationEvidenceRef,string ActorSubject,RegisteredIndividualContact? IndividualContact=null,Guid? IndividualReservationId=null, Guid? GatewayReservationId=null, PaymentConfirmationEvidence? PaymentSms=null);
public sealed record RecordDirectReceiptResult(string Code,Guid? ReceiptId=null);

// Must resolve authoritative bank evidence and reconciliation, actual contributor
// identity, and canonical bank-scoped transaction fingerprint. No caller-supplied
// verification flags or uploaded image alone. No runtime implementation yet.
public interface IDirectReceiptAdmission
{
    Task<VerifiedDirectReceipt?> VerifyAsync(ClaimsPrincipal caller,RecordDirectReceiptCommand command,
        MoonDbContext db,CancellationToken ct);
}

public sealed class DirectFundingReceiptCommands(MoonDbContext db,IDirectReceiptAdmission admission)
{
    public async Task<RecordDirectReceiptResult> RecordAsync(ClaimsPrincipal caller,RecordDirectReceiptCommand cmd,
        CancellationToken ct=default)
    {
        if(cmd.ProjectId==Guid.Empty || cmd.OrganizationId==Guid.Empty || cmd.ExpectedVersionId==Guid.Empty
            || cmd.ExpectedAssociationId==Guid.Empty || cmd.EvidenceId==Guid.Empty || cmd.CommandId==Guid.Empty)
            return new("invalid_receipt_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var authority=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(cmd.OrganizationId),cmd.OrganizationId,"finance.receipt.verify",ct);
        if(!authority.Allowed) return new("receipt_authority_required");
        var actor=caller.FindFirstValue("sub")!;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={cmd.ProjectId} FOR UPDATE",ct);
        var project=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.ProjectId,ct);
        if(project is null || project.Status!=ProjectStatuses.Published || project.PublishedAtUtc is null
            || project.PublishedBySubject!=ApprovedProjectPublication.SystemActor)
            return new("publication_unverified");
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==project.Id
            && x.VersionNumber==project.CurrentVersionNumber,ct);
        var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==project.Id,ct);
        if(version is null || version.Id!=cmd.ExpectedVersionId || !version.IsLocked || version.LockedAtUtc is null
            || version.FundingTargetCurrency!="IRR" || version.FundingTargetMinor is null or <=0
            || association is null || association.AssociationId!=cmd.ExpectedAssociationId
            || association.RegisteredOrganizationId!=cmd.OrganizationId || association.ReviewedVersionNumber!=version.VersionNumber)
            return new("receipt_baseline_changed");
        var digest=CompleteProjectPlan.BuildReview(version).PlanDigest;
        var key=project.Id.ToString();
        var publications=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project" && x.SubjectId==key
            && x.Action==ApprovedProjectPublication.CompletedAction).Take(2).ToListAsync(ct);
        if(digest is null || publications.Count!=1 || !MatchesPublication(publications[0],project,version,association,digest))
            return new("publication_unverified");
        // Old custody-based financial history cannot silently be treated as modern receipts.
        if(await db.FundingCommitments.AsNoTracking().AnyAsync(x=>x.ProjectId==project.Id,ct))
            return new("legacy_financial_history_unresolved");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.official-account:"+cmd.OrganizationId.ToString("D")},0))",ct);
        var proof=await admission.VerifyAsync(caller,cmd,db,ct);
        if(proof is null || proof.ActorSubject!=actor || proof.EvidenceId!=cmd.EvidenceId
            || proof.ProjectId!=cmd.ProjectId || proof.OrganizationId!=cmd.OrganizationId
            || proof.ProjectVersionId!=version.Id || proof.AssociationId!=association.AssociationId
            || proof.AccountRef==Guid.Empty || proof.AccountVerificationEventId==Guid.Empty || proof.ContributorRef==Guid.Empty
            || proof.ContributorKind is not ("COMPANY" or "INDIVIDUAL") || proof.AmountRial<=0
            || proof.ReceivedAtUtc.Offset!=TimeSpan.Zero || proof.ReceivedAtUtc<project.PublishedAtUtc.Value
            || proof.ReceivedAtUtc>DateTimeOffset.UtcNow || !Digest(proof.TransactionFingerprint)
            || !Evidence(proof.EvidenceRef) || !Evidence(proof.ReconciliationEvidenceRef))
            return new("receipt_evidence_unverified");
        var accountHistory=await db.OfficialAccountEvents.AsNoTracking().Where(x=>x.OrganizationId==cmd.OrganizationId)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        RecordedOfficialAccount account;
        try
        {
            // Preserve historical account binding even after account replacement.
            account=OfficialAccountHistory.Replay(cmd.OrganizationId,accountHistory.TakeWhile(x=>x.OccurredAtUtc<=proof.ReceivedAtUtc));
        }
        catch(InvalidOperationException){return new("account_history_invalid");}
        catch(OverflowException){return new("account_history_invalid");}
        if(accountHistory.Zip(accountHistory.Skip(1),(a,b)=>a.OccurredAtUtc>b.OccurredAtUtc).Any(x=>x)
            || account.AccountRef!=proof.AccountRef || account.VerificationEventId!=proof.AccountVerificationEventId)
            return new("receipt_account_unverified");
        // Globally serialize canonical transaction identity and command ID.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-receipt:"+proof.TransactionFingerprint},0))",ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-receipt-command:"+cmd.CommandId.ToString("D")},0))",ct);
        if(await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.CommandId==cmd.CommandId,ct))
            return new("receipt_command_already_recorded");
        if(await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.TransactionFingerprint==proof.TransactionFingerprint,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>(x.Action==Moon.Platform.Api.Modules.Execution.DirectExecutionPayments.PaymentAction
                ||x.Action==Moon.Platform.Api.Modules.Execution.DirectResidualDisposition.ReturnAction)&&x.SubjectType=="execution_bank_transaction"&&x.SubjectId==proof.TransactionFingerprint,ct))
            return new("bank_transaction_already_recorded");
        var contact=proof.IndividualContact;
        if(proof.IndividualReservationId is Guid reservationId)
        {
            var reserved=await IndividualReceiptContact.ReadReservationContactAsync(db,proof,reservationId,ct);
            if(reserved is null||(contact is not null&&(contact.ProjectId!=reserved.ProjectId
                ||contact.ContributorRef!=reserved.ContributorRef||contact.Mobile!=reserved.Mobile)))
                return new("individual_reservation_contact_mismatch");
            contact=reserved;
        }
        if(contact is not null&&(!IndividualReceiptContact.Matches(proof,contact)
            ||!await IndividualReceiptContact.IsConsistentAsync(db,contact,ct)))
            return new("individual_contact_evidence_mismatch");
        var receipt=new DirectFundingReceipt
        {
            ProjectId=cmd.ProjectId,ProjectVersionId=version.Id,AssociationId=association.AssociationId,
            OrganizationId=cmd.OrganizationId,AccountRef=proof.AccountRef,AccountVerificationEventId=proof.AccountVerificationEventId,
            ContributorRef=proof.ContributorRef,ContributorKind=proof.ContributorKind,AmountRial=proof.AmountRial,
            ReceivedAtUtc=proof.ReceivedAtUtc,TransactionFingerprint=proof.TransactionFingerprint,
            EvidenceRef=proof.EvidenceRef,ReconciliationEvidenceRef=proof.ReconciliationEvidenceRef,
            ActorSubject=actor,CommandId=cmd.CommandId,RecordedAtUtc=DateTimeOffset.UtcNow
        };
        if (proof.GatewayReservationId is Guid gatewayReservationId)
        {
            var reservation = await db.DirectContributionReservations.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == gatewayReservationId, ct);
            if (reservation is null || proof.EvidenceId != reservation.Id || reservation.ProjectId != receipt.ProjectId
                || reservation.ProjectVersionId != receipt.ProjectVersionId || reservation.AssociationId != receipt.AssociationId
                || reservation.OrganizationId != receipt.OrganizationId || reservation.AccountRef != receipt.AccountRef
                || reservation.AccountVerificationEventId != receipt.AccountVerificationEventId
                || reservation.ContributorKind != receipt.ContributorKind || reservation.ContributorRef != receipt.ContributorRef
                || reservation.AmountRial != receipt.AmountRial || receipt.ReceivedAtUtc < reservation.ReservedAtUtc
                || await DirectGatewayOrderStore.ReadAsync(db, reservation, ct) is null)
                return new("gateway_reservation_mismatch");

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-resolution-command:" + cmd.CommandId.ToString("D")},0))", ct);
            if (await db.DirectReservationResolutions.AsNoTracking().AnyAsync(row =>
                row.ReservationId == reservation.Id || row.CommandId == cmd.CommandId, ct))
                return new("reservation_already_resolved");
        }
        // Never round actual receipts or discard an actual excess. Initiation
        // denomination/capacity gates are separate. Corrections/refunds require
        // a separate approved append-only workflow.
        db.DirectFundingReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor,"funding.direct_receipt.reconciled","direct_receipt",
            receipt.Id.ToString(),cmd.CommandId.ToString("D"),OrganizationId:cmd.OrganizationId.ToString(),ProjectId:key,
            AfterJson:JsonSerializer.Serialize(new {receipt.Id,receipt.ProjectVersionId,receipt.AssociationId,
                receipt.AccountVerificationEventId,receipt.AmountRial,receipt.ReceivedAtUtc})),ct);
        if(contact is not null)
            await IndividualReceiptContact.RecordAsync(db,receipt,contact,ct);
        // A company-panel binding uses the verified company organization ID, never a representative ID.
        if (receipt.ContributorKind == "COMPANY" && await db.Organizations.AsNoTracking()
            .AnyAsync(x => x.Id == receipt.ContributorRef && x.Type == "company", ct))
        {
            var companyId = receipt.ContributorRef;
            var attribution = new CompanyReceiptAttribution(receipt.Id, companyId, receipt.ProjectId, receipt.AssociationId);
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, CompanyReceiptEndpoints.AttributionAction,
                "direct_receipt", receipt.Id.ToString("D"), cmd.CommandId.ToString("D"),
                OrganizationId: companyId.ToString("D"), ProjectId: key, AfterJson: JsonSerializer.Serialize(attribution)), ct);
        }
        if (proof.GatewayReservationId is Guid resolvedReservation)
        {
            db.DirectReservationResolutions.Add(new DirectReservationResolution
            {
                ReservationId = resolvedReservation,
                CommandId = cmd.CommandId,
                ReceiptId = receipt.Id,
                EvidenceRef = proof.ReconciliationEvidenceRef,
                ActorSubject = actor,
                ResolvedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, "funding.direct_reservation.resolved",
                "direct_reservation", resolvedReservation.ToString("D"), cmd.CommandId.ToString("D"),
                OrganizationId: cmd.OrganizationId.ToString("D"), ProjectId: key,
                AfterJson: JsonSerializer.Serialize(new { ReceiptId = receipt.Id, NoPaymentConclusivelyEstablished = false })), ct);
        }
        if (proof.PaymentSms is not null || proof.GatewayReservationId is not null)
            await DirectPaymentSmsNotice.RecordAsync(db, receipt, proof, contact, ct);
        await tx.CommitAsync(ct);
        return new("recorded",receipt.Id);
    }

    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private static bool Digest(string? s)=>s is {Length:64}&&s.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static bool MatchesPublication(AuditEvent a,Project p,ProjectVersion v,ProjectReceivingOrganization association,string digest)
    {
        if(a.ActorSubject!=ApprovedProjectPublication.SystemActor || a.ProjectId!=p.Id.ToString()
            || a.OrganizationId!=p.OrganizationId.ToString() || a.CorrelationId!=association.CorrelationId) return false;
        try
        {
            using var d=JsonDocument.Parse(a.AfterJson??"null");var e=d.RootElement;
            if(e.ValueKind!=JsonValueKind.Object || e.EnumerateObject().GroupBy(x=>x.Name).Any(g=>g.Count()!=1)) return false;
            return e.TryGetProperty("Status",out var status)&&status.ValueKind==JsonValueKind.String&&status.GetString()==ProjectStatuses.Published
                && e.TryGetProperty("VersionId",out var ver)&&ver.ValueKind==JsonValueKind.String&&ver.TryGetGuid(out var id)&&id==v.Id
                && e.TryGetProperty("PlanDigest",out var hash)&&hash.ValueKind==JsonValueKind.String&&hash.GetString()==digest
                && e.TryGetProperty("AssociationId",out var ar)&&ar.ValueKind==JsonValueKind.String&&ar.TryGetGuid(out var aid)&&aid==association.AssociationId
                && e.TryGetProperty("PublishedAtUtc",out var time)&&time.ValueKind==JsonValueKind.String
                && time.TryGetDateTimeOffset(out var date)&&date==p.PublishedAtUtc;
        }
        catch(JsonException){return false;}
    }
}

