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
    public static bool Matches(VerifiedDirectReceipt receipt,RegisteredIndividualContact contact)=>
        receipt.ContributorKind=="INDIVIDUAL"&&receipt.ProjectId==contact.ProjectId
        &&receipt.ContributorRef==contact.ContributorRef&&contact.ContributorRef!=Guid.Empty
        &&KeycloakAccountClient.NormalizeMobile(contact.Mobile)==contact.Mobile&&contact.Mobile is not null
        &&!string.IsNullOrWhiteSpace(contact.SourceRef)&&contact.SourceRef.Length<=200;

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
        return mobiles[0];
    }

    private sealed class PrivateContactRow
    {
        public Guid ContributorRef {get;set;}
        public string? Mobile {get;set;}
        public string? SourceRef {get;set;}
    }
}
