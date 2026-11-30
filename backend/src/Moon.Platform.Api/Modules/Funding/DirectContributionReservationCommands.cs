using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record ReserveContributionCommand(Guid CommandId,Guid ProjectId,Guid ExpectedVersionId,
    Guid ExpectedAssociationId,Guid ExpectedAccountVerificationId,long AmountRial);
public sealed record VerifiedContributionAdmission(Guid CommandId,Guid ProjectId,Guid VersionId,Guid AssociationId,
    Guid AccountVerificationId,Guid ContributorRef,string ContributorKind,long AmountRial,DateTimeOffset PublishedAtUtc,
    DateTimeOffset FundingClosesAtUtc,bool CompleteHistory,bool CurrentAccountReady,string EvidenceRef,RegisteredIndividualContact? IndividualContact=null);
public sealed record ResolveContributionReservationCommand(Guid CommandId,Guid ReservationId,Guid OrganizationId,
    Guid? ReceiptId);
public sealed record VerifiedReservationResolution(Guid CommandId,Guid ReservationId,Guid? ReceiptId,
    string ActorSubject,string EvidenceRef,bool NoPaymentConclusivelyEstablished);
public sealed record DirectReservationResult(string Code,Guid? ReservationId=null);

public interface IContributionReservationAdmission
{
    // Server-only: verify contributor identity, authoritative financial history,
    // account readiness and one-month cutoff from the actual publication.
    // The calendar convention must come from the approved policy, not the client.
    Task<VerifiedContributionAdmission?> VerifyAsync(ClaimsPrincipal caller,ReserveContributionCommand command,
        MoonDbContext db,CancellationToken ct);
    // A failed, abandoned or expired UI session is not proof of no payment.
    Task<VerifiedReservationResolution?> ResolveAsync(ClaimsPrincipal caller,ResolveContributionReservationCommand command,
        MoonDbContext db,CancellationToken ct);
}

public sealed class DirectContributionReservationCommands(MoonDbContext db,IContributionReservationAdmission admission)
{
    public Task<DirectReservationResult> ReserveAsync(ClaimsPrincipal caller, ReserveContributionCommand cmd,
        CancellationToken ct = default) => ReserveAsync(caller, cmd, allowCheckoutRetry: false, ct);

    internal Task<DirectReservationResult> ReserveForCheckoutAsync(ClaimsPrincipal caller, ReserveContributionCommand cmd,
        CancellationToken ct) => ReserveAsync(caller, cmd, allowCheckoutRetry: true, ct);

    private async Task<DirectReservationResult> ReserveAsync(ClaimsPrincipal caller, ReserveContributionCommand cmd,
        bool allowCheckoutRetry, CancellationToken ct)
    {
        var checkoutSubject = allowCheckoutRetry ? RecordedCheckoutStatusAccess.ReadSubject(caller) : null;
        if (allowCheckoutRetry && checkoutSubject is null) return new("checkout_identity_required");

        if(cmd.CommandId==Guid.Empty || cmd.ProjectId==Guid.Empty || cmd.ExpectedVersionId==Guid.Empty
            || cmd.ExpectedAssociationId==Guid.Empty || cmd.ExpectedAccountVerificationId==Guid.Empty)
            return new("invalid_reservation");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await LockAuthority(ct);
        await LockProject(cmd.ProjectId,ct);
        var p=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.ProjectId,ct);
        if(p is null || p.Status!=ProjectStatuses.Published || p.PublishedAtUtc is null
            || p.PublishedBySubject!=ApprovedProjectPublication.SystemActor) return new("publication_unverified");
        var v=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==p.Id && x.VersionNumber==p.CurrentVersionNumber,ct);
        var a=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==p.Id,ct);
        if(v is null || v.Id!=cmd.ExpectedVersionId || !v.IsLocked || v.LockedAtUtc is null
            || v.FundingTargetCurrency!="IRR" || v.FundingTargetMinor is null or <=0
            || a is null || a.AssociationId!=cmd.ExpectedAssociationId || a.ReviewedVersionNumber!=v.VersionNumber)
            return new("reservation_baseline_changed");
        if(await DirectFinancialCorrection.HasUnresolvedProjectionAsync(db,p.Id,ct))return new("financial_correction_unresolved");
        var key=p.Id.ToString();
        var digest=CompleteProjectPlan.BuildReview(v).PlanDigest;
        var publications=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project" && x.SubjectId==key
            && x.Action==ApprovedProjectPublication.CompletedAction).Take(2).ToListAsync(ct);
        if(digest is null || publications.Count!=1
            || !DirectFundingReceiptCommands.MatchesPublication(publications[0],p,v,a,digest))
            return new("publication_unverified");
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="project" && x.SubjectId==key &&
            (x.Action=="execution.project.stopped" || x.Action=="execution.operational_closed" || x.Action=="execution.start.authorized" || x.Action==DirectFundingClosure.Action),ct))
            return new("funding_closed");
        if(!await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==p.OrganizationId && x.Type=="startup" && x.Status=="active",ct))
            return new("startup_owner_not_active");
        if(await db.FundingCommitments.AsNoTracking().AnyAsync(x=>x.ProjectId==p.Id,ct))
            return new("legacy_financial_history_unresolved");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={a.RegisteredOrganizationId} FOR UPDATE",ct);
        if(!await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==a.RegisteredOrganizationId && x.Status=="active"
            && (x.Type=="supervisor"||x.Type=="emdad"),ct)) return new("account_unavailable");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.official-account:"+a.RegisteredOrganizationId.ToString("D")},0))",ct);
        var proof=await admission.VerifyAsync(caller,cmd,db,ct);
        var clock=DateTimeOffset.UtcNow;
        var now=new DateTimeOffset(clock.Ticks-clock.Ticks%10,TimeSpan.Zero);
        if(proof is null || proof.CommandId!=cmd.CommandId || proof.ProjectId!=p.Id || proof.VersionId!=v.Id
            || proof.AssociationId!=a.AssociationId || proof.AccountVerificationId!=cmd.ExpectedAccountVerificationId
            || proof.PublishedAtUtc!=p.PublishedAtUtc || proof.ContributorRef==Guid.Empty || proof.AmountRial!=cmd.AmountRial
            || proof.ContributorKind is not ("COMPANY" or "INDIVIDUAL") || !Evidence(proof.EvidenceRef)
            || proof.FundingClosesAtUtc.Offset!=TimeSpan.Zero || proof.FundingClosesAtUtc<=p.PublishedAtUtc.Value
            || proof.FundingClosesAtUtc-p.PublishedAtUtc.Value>TimeSpan.FromDays(31))
            return new("contribution_evidence_unverified");
        if(proof.IndividualContact is { } contact&&(!IndividualReceiptContact.Matches(proof,contact)
            ||!await IndividualReceiptContact.IsConsistentAsync(db,contact,ct)))return new("individual_contact_evidence_mismatch");
        // 31 days is only an outer safety bound, not the chosen calendar policy.
        if(now>=proof.FundingClosesAtUtc || now>=FundingCalendar.ClosesAtUtc(p.PublishedAtUtc.Value))
            return new("funding_closed");
        RecordedOfficialAccount account;
        try{account=OfficialAccountHistory.Replay(a.RegisteredOrganizationId,await db.OfficialAccountEvents.AsNoTracking()
            .Where(x=>x.OrganizationId==a.RegisteredOrganizationId).OrderBy(x=>x.Revision).ToListAsync(ct));}
        catch(InvalidOperationException){return new("account_history_invalid");}
        catch(OverflowException){return new("account_history_invalid");}
        if(account.AccountRef is not Guid accountRef || account.VerificationEventId!=cmd.ExpectedAccountVerificationId)
            return new("account_unavailable");
        var existing = await db.DirectContributionReservations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == cmd.CommandId, ct);
        if (existing is not null)
        {
            if (allowCheckoutRetry && proof.CompleteHistory && proof.CurrentAccountReady
                && existing.ProjectId == p.Id && existing.ProjectVersionId == v.Id
                && existing.AssociationId == a.AssociationId && existing.OrganizationId == a.RegisteredOrganizationId
                && existing.AccountRef == accountRef && existing.AccountVerificationEventId == cmd.ExpectedAccountVerificationId
                && existing.ContributorRef == proof.ContributorRef && existing.ContributorKind == proof.ContributorKind
                && existing.AmountRial == cmd.AmountRial && existing.FundingClosesAtUtc == proof.FundingClosesAtUtc
                && await new RecordedCheckoutStatusAccess().CanReadAsync(caller, existing, db, ct))
                return new("reserved", existing.Id);
            return new("reservation_command_already_recorded");
        }
        if(await db.DirectContributionReservations.AsNoTracking().AnyAsync(x=>x.ProjectId==p.Id
            && x.FundingClosesAtUtc!=proof.FundingClosesAtUtc,ct)) return new("funding_window_changed");
        if(await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.ProjectId==p.Id
            && (x.AssociationId!=a.AssociationId||x.ProjectVersionId!=v.Id),ct)) return new("financial_history_unresolved");
        var raised=await db.DirectFundingReceipts.AsNoTracking().Where(x=>x.ProjectId==p.Id)
            .SumAsync(x=>(decimal)x.AmountRial,ct);
        var pending=await db.DirectContributionReservations.AsNoTracking().Where(x=>x.ProjectId==p.Id
            && !db.DirectReservationResolutions.Any(r=>r.ReservationId==x.Id)).SumAsync(x=>(decimal)x.AmountRial,ct);
        var pendingResidual=await DirectResidualCapacity.ReadPendingAsync(db,p.Id,v.Id,a.AssociationId,a.RegisteredOrganizationId,ct);
        if(pendingResidual is null)return new("residual_capacity_history_invalid");
        pending+=pendingResidual.Value.Amount;
        if(raised>long.MaxValue||pending>long.MaxValue) return new("financial_amount_overflow");
        var capacity=FundingCapacityBoundary.Check(new(v.FundingTargetMinor.Value,(long)raised,(long)pending,
            proof.CompleteHistory,true,proof.CurrentAccountReady),cmd.AmountRial);
        if(!capacity.Allowed) return new(capacity.Code);
        var row=new DirectContributionReservation{Id=cmd.CommandId,ProjectId=p.Id,ProjectVersionId=v.Id,
            AssociationId=a.AssociationId,OrganizationId=a.RegisteredOrganizationId,AccountRef=accountRef,
            AccountVerificationEventId=cmd.ExpectedAccountVerificationId,ContributorRef=proof.ContributorRef,
            ContributorKind=proof.ContributorKind,AmountRial=cmd.AmountRial,FundingClosesAtUtc=proof.FundingClosesAtUtc,
            ReservedAtUtc=now,EvidenceRef=proof.EvidenceRef};
        db.DirectContributionReservations.Add(row);
        await db.SaveChangesAsync(ct);
        if(proof.IndividualContact is { } registeredContact)
            await IndividualReceiptContact.RecordReservationAsync(db,row,registeredContact,ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest("contributor:"+proof.ContributorRef.ToString("D"),
            "funding.direct_reservation.created","direct_reservation",row.Id.ToString(),cmd.CommandId.ToString(),
            OrganizationId:row.OrganizationId.ToString(),ProjectId:key,AfterJson:JsonSerializer.Serialize(new
            {row.Id,row.AmountRial,row.FundingClosesAtUtc,row.ProjectVersionId,row.AssociationId,row.AccountVerificationEventId})),ct);
        if (checkoutSubject is not null)
            await RecordedCheckoutStatusAccess.BindAsync(db, row, checkoutSubject, ct);
        await tx.CommitAsync(ct);
        return new("reserved",row.Id);
    }

    public async Task<DirectReservationResult> ResolveAsync(ClaimsPrincipal caller,ResolveContributionReservationCommand cmd,CancellationToken ct=default)
    {
        if(cmd.CommandId==Guid.Empty||cmd.ReservationId==Guid.Empty||cmd.OrganizationId==Guid.Empty||cmd.ReceiptId==Guid.Empty)
            return new("invalid_resolution");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,PrincipalDesignationHistory.OrganizationScope(cmd.OrganizationId),
            cmd.OrganizationId,"finance.receipt.verify",ct);
        if(!auth.Allowed) return new("receipt_authority_required");
        var reservation=await db.DirectContributionReservations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.ReservationId,ct);
        if(reservation is null||reservation.OrganizationId!=cmd.OrganizationId) return new("reservation_not_found");
        await LockProject(reservation.ProjectId,ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-resolution-command:" + cmd.CommandId.ToString("D")},0))", ct);
        if(await db.DirectReservationResolutions.AsNoTracking().AnyAsync(x=>x.ReservationId==reservation.Id
            || x.CommandId==cmd.CommandId,ct)) return new("reservation_already_resolved");
        var proof=await admission.ResolveAsync(caller,cmd,db,ct);
        if(proof is null||proof.CommandId!=cmd.CommandId||proof.ReservationId!=reservation.Id||proof.ReceiptId!=cmd.ReceiptId
            || proof.ActorSubject!=caller.FindFirstValue("sub")||!Evidence(proof.EvidenceRef))
            return new("resolution_evidence_unverified");
        if(cmd.ReceiptId is Guid rid)
        {
            var r=await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==rid,ct);
            if(r is null||r.ProjectId!=reservation.ProjectId||r.ProjectVersionId!=reservation.ProjectVersionId
                || r.AssociationId!=reservation.AssociationId||r.OrganizationId!=reservation.OrganizationId
                || r.AccountRef!=reservation.AccountRef||r.AccountVerificationEventId!=reservation.AccountVerificationEventId
                || r.ContributorRef!=reservation.ContributorRef||r.ContributorKind!=reservation.ContributorKind
                || r.AmountRial!=reservation.AmountRial||r.ReceivedAtUtc<reservation.ReservedAtUtc
                || proof.NoPaymentConclusivelyEstablished) return new("reservation_receipt_mismatch");
            var receiptKey=rid.ToString("D");
            if(await db.DirectReservationResolutions.AsNoTracking().AnyAsync(x=>x.ReceiptId==rid,ct)
                ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.Action==DirectResidualDisposition.TransferReceiptAction
                    &&x.SubjectType=="residual_transfer_receipt"&&x.SubjectId==receiptKey,ct))
                return new("receipt_already_linked");
        }
        else if(!proof.NoPaymentConclusivelyEstablished) return new("payment_outcome_unresolved");
        db.DirectReservationResolutions.Add(new(){ReservationId=reservation.Id,CommandId=cmd.CommandId,
            ReceiptId=cmd.ReceiptId,EvidenceRef=proof.EvidenceRef,ActorSubject=proof.ActorSubject,ResolvedAtUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(proof.ActorSubject,"funding.direct_reservation.resolved",
            "direct_reservation",reservation.Id.ToString(),cmd.CommandId.ToString(),OrganizationId:cmd.OrganizationId.ToString(),
            ProjectId:reservation.ProjectId.ToString(),AfterJson:JsonSerializer.Serialize(new {cmd.ReceiptId,proof.NoPaymentConclusivelyEstablished})),ct);
        await tx.CommitAsync(ct);
        return new("resolved",reservation.Id);
    }
    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private Task<int> LockAuthority(CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:moon"},0))",ct);
    private Task<int> LockProject(Guid id,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id} FOR UPDATE",ct);
}
