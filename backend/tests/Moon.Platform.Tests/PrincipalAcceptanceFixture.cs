using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Tests;

// Disposable PostgreSQL fixture only. Not a runtime admission implementation.
internal static class PrincipalAcceptanceFixture
{
    internal static async Task AcceptAsync(MoonDbContext db,string scope,Guid? org,AppUser user)
    {
        var appointed=new PrincipalDesignationEvent
        {
            ScopeKey=scope,OrganizationId=org,TargetUserId=user.Id,TargetSubject=user.ExternalSubject,
            Revision=1,Kind=PrincipalDesignationKinds.Appointed,ActorSubject="fixture-appointing-authority",
            EvidenceRef="fixture-only",CorrelationId=Guid.NewGuid().ToString(),OccurredAtUtc=DateTimeOffset.UtcNow
        };
        db.PrincipalDesignationEvents.Add(appointed);
        await db.SaveChangesAsync();
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey=scope,OrganizationId=org,TargetUserId=user.Id,TargetSubject=user.ExternalSubject,
            Revision=2,PreviousEventId=appointed.Id,Kind=PrincipalDesignationKinds.Accepted,
            ActorSubject=user.ExternalSubject,EvidenceRef="fixture-only",CorrelationId=Guid.NewGuid().ToString(),
            OccurredAtUtc=DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }
}
