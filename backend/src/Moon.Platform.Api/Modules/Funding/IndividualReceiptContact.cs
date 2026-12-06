using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

// Trusted receipt admission supplies the registered checkout mobile and its source
// reference, not a Keycloak user or an arbitrary HTTP caller's claimed payment.
// The ref is a project-scoped opaque contributor identifier, not a user account.
public sealed record RegisteredIndividualContact(Guid ProjectId,Guid ContributorRef,string Mobile,string SourceRef);

public static class IndividualReceiptContact
{
    internal const string ManualBankSourcePrefix = "manual-bank:";

    public static bool Matches(VerifiedDirectReceipt receipt,RegisteredIndividualContact contact)=>
        receipt.ContributorKind=="INDIVIDUAL"&&receipt.ProjectId==contact.ProjectId
        &&receipt.ContributorRef==contact.ContributorRef&&contact.ContributorRef!=Guid.Empty
        &&KeycloakAccountClient.NormalizeMobile(contact.Mobile)==contact.Mobile&&contact.Mobile is not null
        &&!string.IsNullOrWhiteSpace(contact.SourceRef)&&contact.SourceRef.Length<=200;

    internal static bool Matches(VerifiedContributionAdmission proof,RegisteredIndividualContact contact)=>
        proof.ContributorKind=="INDIVIDUAL"&&proof.ProjectId==contact.ProjectId
        &&proof.ContributorRef==contact.ContributorRef&&contact.ContributorRef!=Guid.Empty
        &&contact.Mobile is not null&&KeycloakAccountClient.NormalizeMobile(contact.Mobile)==contact.Mobile
        &&!string.IsNullOrWhiteSpace(contact.SourceRef)&&contact.SourceRef.Length<=200;

    // Existing reservation and receipt mappings must agree under the project lock.
    internal static async Task<bool> IsConsistentAsync(MoonDbContext db,RegisteredIndividualContact contact,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return false;
        var rows=await db.Database.SqlQuery<PrivateContactRow>($"""
            SELECT r."ContributorRef",c."Mobile",c."SourceRef"
            FROM moon.direct_funding_receipts r JOIN moon.individual_receipt_contacts c ON c."ReceiptId"=r."Id"
            WHERE r."ProjectId"={contact.ProjectId} AND (r."ContributorRef"={contact.ContributorRef} OR c."Mobile"={contact.Mobile})
            UNION ALL
            SELECT r."ContributorRef",c."Mobile",c."SourceRef"
            FROM moon.direct_contribution_reservations r JOIN moon.individual_reservation_contacts c ON c."ReservationId"=r."Id"
            WHERE r."ProjectId"={contact.ProjectId} AND (r."ContributorRef"={contact.ContributorRef} OR c."Mobile"={contact.Mobile})
            """).ToListAsync(ct);
        return rows.All(x=>x.ContributorRef==contact.ContributorRef&&x.Mobile==contact.Mobile);
    }

    internal static async Task<Guid?> FindContributorAsync(MoonDbContext db, Guid projectId, string mobile, CancellationToken ct)
    {
        var matches = await db.Database.SqlQuery<Guid>($"""
            SELECT r."ContributorRef" AS "Value"
            FROM moon.direct_funding_receipts r JOIN moon.individual_receipt_contacts c ON c."ReceiptId"=r."Id"
            WHERE r."ProjectId"={projectId} AND c."Mobile"={mobile}
            UNION
            SELECT r."ContributorRef" AS "Value"
            FROM moon.direct_contribution_reservations r JOIN moon.individual_reservation_contacts c ON c."ReservationId"=r."Id"
            WHERE r."ProjectId"={projectId} AND c."Mobile"={mobile}
            """).ToListAsync(ct);
        return matches.Count == 1 ? matches[0] : null;
    }

    internal static async Task RecordReservationAsync(MoonDbContext db,DirectContributionReservation row,RegisteredIndividualContact contact,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||row.ContributorKind!="INDIVIDUAL"
            ||row.ProjectId!=contact.ProjectId||row.ContributorRef!=contact.ContributorRef
            ||contact.Mobile is null||KeycloakAccountClient.NormalizeMobile(contact.Mobile)!=contact.Mobile
            ||string.IsNullOrWhiteSpace(contact.SourceRef)||contact.SourceRef.Length>200)
            throw new InvalidOperationException("Invalid private reservation contact.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO moon.individual_reservation_contacts ("ReservationId","Mobile","SourceRef")
            VALUES ({row.Id},{contact.Mobile},{contact.SourceRef})
            """,ct);
    }

    // A trusted receipt source must identify the exact reservation; matching a
    // phone or amount alone is never proof of a particular bank transaction.
    internal static async Task<RegisteredIndividualContact?> ReadReservationContactAsync(MoonDbContext db,
        VerifiedDirectReceipt proof,Guid reservationId,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||reservationId==Guid.Empty||proof.ContributorKind!="INDIVIDUAL")return null;
        var r=await db.DirectContributionReservations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reservationId,ct);
        if(r is null||r.ProjectId!=proof.ProjectId||r.ProjectVersionId!=proof.ProjectVersionId
            ||r.AssociationId!=proof.AssociationId||r.OrganizationId!=proof.OrganizationId
            ||r.AccountRef!=proof.AccountRef||r.AccountVerificationEventId!=proof.AccountVerificationEventId
            ||r.ContributorKind!=proof.ContributorKind||r.ContributorRef!=proof.ContributorRef
            ||r.AmountRial!=proof.AmountRial||proof.ReceivedAtUtc<r.ReservedAtUtc
            ||await db.DirectReservationResolutions.AsNoTracking().AnyAsync(x=>x.ReservationId==reservationId,ct))return null;
        var rows=await db.Database.SqlQuery<PrivateContactRow>($"""
            SELECT r."ContributorRef",c."Mobile",c."SourceRef"
            FROM moon.direct_contribution_reservations r JOIN moon.individual_reservation_contacts c ON c."ReservationId"=r."Id"
            WHERE r."Id"={reservationId}
            """).ToListAsync(ct);
        if(rows.Count!=1||rows[0].Mobile is not string mobile||rows[0].SourceRef is not string source)return null;
        var contact=new RegisteredIndividualContact(proof.ProjectId,proof.ContributorRef,mobile,source);
        return Matches(proof,contact)&&await IsConsistentAsync(db,contact,ct)?contact:null;
    }

    // Deliberately private SQL store, not in generic receipt, audit, outbox or public JSON.
    // Called in the same receipt transaction under the existing project lock.
    internal static async Task RecordAsync(MoonDbContext db,DirectFundingReceipt receipt,RegisteredIndividualContact contact,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||receipt.ContributorKind!="INDIVIDUAL"
            ||receipt.ProjectId!=contact.ProjectId||receipt.ContributorRef!=contact.ContributorRef
            ||KeycloakAccountClient.NormalizeMobile(contact.Mobile)!=contact.Mobile||contact.Mobile is null
            ||string.IsNullOrWhiteSpace(contact.SourceRef)||contact.SourceRef.Length>200)
            throw new InvalidOperationException("Invalid private receipt contact.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO moon.individual_receipt_contacts ("ReceiptId","Mobile","SourceRef")
            VALUES ({receipt.Id},{contact.Mobile},{contact.SourceRef})
            """,ct);
    }

    // No fallback to browser state, sample data, account lookup or invented contact.
    // Conflicting numbers or missing source bindings are not guessed. Different
    // opaque refs for the same number are ambiguous and fail closed rather than
    // sending the same report twice.
    public static async Task<string?> ResolveAsync(MoonDbContext db,Guid projectId,Guid contributorRef,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null||projectId==Guid.Empty||contributorRef==Guid.Empty)return null;
        var rows=await db.Database.SqlQuery<PrivateContactRow>($"""
            SELECT r."ContributorRef",c."Mobile",c."SourceRef"
            FROM moon.direct_funding_receipts r
            LEFT JOIN moon.individual_receipt_contacts c ON c."ReceiptId"=r."Id"
            WHERE r."ProjectId"={projectId} AND r."ContributorKind"='INDIVIDUAL'
            """).ToListAsync(ct);
        var own=rows.Where(x=>x.ContributorRef==contributorRef).ToArray();
        if(own.Length==0||own.Any(x=>x.Mobile is null||KeycloakAccountClient.NormalizeMobile(x.Mobile)!=x.Mobile
            ||string.IsNullOrWhiteSpace(x.SourceRef)))return null;
        var mobiles=own.Select(x=>x.Mobile).Distinct(StringComparer.Ordinal).ToArray();
        if(mobiles.Length!=1||rows.Any(x=>x.ContributorRef!=contributorRef&&x.Mobile==mobiles[0]))return null;
        // A bank operator records the phone as participation information. Only
        // a separately sourced checkout contact is usable for report notices.
        return own.Any(x => !x.SourceRef!.StartsWith(ManualBankSourcePrefix, StringComparison.Ordinal))
            ? mobiles[0] : null;
    }

    private sealed class PrivateContactRow
    {
        public Guid ContributorRef {get;set;}
        public string? Mobile {get;set;}
        public string? SourceRef {get;set;}
    }
}
