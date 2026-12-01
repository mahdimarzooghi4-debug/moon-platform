using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record SetDelegatedCapabilityCommand(string ScopeKey, Guid? OrganizationId, Guid TargetUserId,
    string Operation, bool Grant, int ExpectedRevision, Guid CommandId);
public sealed record ScopedCapabilityResult(string Code, int? Revision = null)
{
    public bool Allowed => Code == "allowed";
}

// Central Moon administration uses the authenticated system_admin role and active identity.
// Other panels retain their accepted designation and delegation requirements.
// Internal only until principal bootstrap/acceptance and account lifecycle are wired.
// Authorization must be evaluated in the SAME transaction as the protected operation.
public interface IMoonInternalRoleVerifier
{
    Task<bool> IsActiveMoonAdminAsync(string subject,CancellationToken ct);
}

public sealed class ScopedCapabilityService(MoonDbContext db, IMoonInternalRoleVerifier? moonRoleVerifier=null)
{
    public async Task<ScopedCapabilityResult> AuthorizeAsync(ClaimsPrincipal caller, string scope, Guid? org,
        string operation, CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null) return new("transaction_required");
        var panel=DelegatedCapabilityHistory.Panel(scope,org);
        if(panel is null || (!PrincipalCapabilityBoundary.IsDelegable(panel,operation)
            && operation!=PrincipalCapabilityBoundary.ManageSubordinateAccess))
            return new("operation_not_supported");
        var worker=IsAinehWorker(caller,panel);
        // Worker claims never admit principal-only account management.
        if(worker&&operation==PrincipalCapabilityBoundary.ManageSubordinateAccess)
            return new("authority_required");
        var subject=Subject(caller,panel);
        if(subject is null) return new("authority_required");
        await LockScope(scope,ct);
        if(!await ContextReady(scope,org,ct)) return new("scope_unavailable");
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.ExternalSubject==subject,ct);
        if(user is null || !await ActiveUser(user.Id,subject,ct)) return new("authority_required");
        // Separate exact manager and worker identities; never fall back to
        // legacy role admission for a staged account.
        var stagedManager = StagedManager(caller, panel);
        if (!worker && stagedManager is null && await HasStagedMembership(user.Id, ct))
            return new("role_reconciliation_required");
        // Owner-approved DEC-0008 amendment: no synthetic appointment or grant.
        if(panel=="moon") return new("allowed");
        var member=worker
            ? await AinehWorkerMembership(org,user.Id,ct)
            : stagedManager is null
                ? await MembershipId(panel,org,user.Id,ct)
                : await StagedManagerMembership(panel,org,user.Id,ct);
        if(panel!="moon" && member is null) return new("scope_membership_required");
        var current=await ReadPrincipal(scope,org,ct);
        if(current is null) return new("principal_history_invalid");
        if(!worker && current.State==PrincipalDesignationHistory.Accepted && current.RecordedUserId==user.Id
            && current.RecordedSubject==subject && current.LastEventId is Guid acceptance)
        {
            var accepted=await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync(x=>x.Id==acceptance,ct);
            if(await AuthorityInterrupted(user.Id,member,org,accepted.OccurredAtUtc,ct)) return new("authority_interrupted");
            return new("allowed",current.Revision);
        }
        // A manager role alone must not become a delegated operator.
        if(stagedManager is not null || operation==PrincipalCapabilityBoundary.ManageSubordinateAccess)
            return new("principal_required");
        var events=await ReadGrants(scope,user.Id,operation,ct);
        if(events.Any(e=>e.TargetSubject!=subject)) return new("delegation_identity_mismatch");
        DelegatedCapabilityState grant;
        try {grant=DelegatedCapabilityHistory.Replay(scope,org,user.Id,operation,events);}
        catch(InvalidOperationException){return new("delegation_history_invalid");}
        catch(OverflowException){return new("delegation_history_invalid");}
        if(!grant.Granted || grant.GrantedAtUtc is not DateTimeOffset grantedAt) return new("delegation_required");
        if(await AuthorityInterrupted(user.Id,member,org,grantedAt,ct)) return new("authority_interrupted");
        // An old subordinate grant cannot restore powers removed with a subsequent
        // principal appointment. A new principal can explicitly revoke/regrant it.
        if(await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(x=>x.ScopeKey==scope
            && x.TargetUserId==user.Id && x.Kind==PrincipalDesignationKinds.Accepted && x.OccurredAtUtc>=grantedAt,ct))
            return new("delegation_requires_renewal");
        return new("allowed",grant.Revision);
    }

    public async Task<bool> AuthorizeAinehAsync(ClaimsPrincipal caller,string operation,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null) return false;
        await LockScope("aineh",ct);
        var houses=await db.Organizations.AsNoTracking().Where(x=>x.Type=="creative_house")
            .Select(x=>x.Id).Take(2).ToListAsync(ct);
        return houses.Count==1 && (await AuthorizeAsync(caller,"aineh",houses[0],operation,ct)).Allowed;
    }

    public Task<bool> AuthorizeAinehPrincipalAsync(ClaimsPrincipal caller, CancellationToken ct = default) =>
        AuthorizeAinehAsync(caller, PrincipalCapabilityBoundary.ManageSubordinateAccess, ct);

    // Startup has no delegated users. Check the actual project owner and the sole
    // active startup account in the same transaction, before accepting report evidence.
    public async Task<bool> AuthorizeStartupReportAsync(ClaimsPrincipal caller,Guid projectId,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null || caller.Identity?.IsAuthenticated!=true
            || !caller.HasClaim("roles",SystemRoles.Startup)) return false;
        var subjects=caller.FindAll("sub").Select(x=>x.Value).ToArray();
        if(subjects.Length!=1 || string.IsNullOrWhiteSpace(subjects[0]) || subjects[0].Length>200) return false;
        await LockScope("moon",ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE",ct);
        var project=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==projectId,ct);
        if(project is null) return false;
        var org=project.OrganizationId;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={org} FOR UPDATE",ct);
        if(!await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==org && x.Type=="startup" && x.Status=="active",ct))
            return false;
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.ExternalSubject==subjects[0],ct);
        if(user is null || !await ActiveUser(user.Id,subjects[0],ct)) return false;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.memberships WHERE \"OrganizationId\"={org} FOR UPDATE",ct);
        var members=await (from member in db.Memberships.AsNoTracking()
            join account in db.Users.AsNoTracking() on member.UserId equals account.Id
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where member.OrganizationId==org && member.IsActive && account.IsActive
                && role.Id==SystemRoles.StartupId && role.Code==SystemRoles.Startup
            select account.Id).Distinct().Take(2).ToListAsync(ct);
        return members.Count==1 && members[0]==user.Id;
    }

    public async Task<ScopedCapabilityResult> SetAsync(ClaimsPrincipal caller,SetDelegatedCapabilityCommand cmd,
        CancellationToken ct=default)
    {
        // Central role authority makes per-operation Moon grants obsolete. History is retained.
        if(cmd.ScopeKey=="moon") return new("central_delegation_retired");
        var panel=DelegatedCapabilityHistory.Panel(cmd.ScopeKey,cmd.OrganizationId);
        if(panel is null || !PrincipalCapabilityBoundary.IsDelegable(panel,cmd.Operation)
            || cmd.TargetUserId==Guid.Empty || cmd.CommandId==Guid.Empty || cmd.ExpectedRevision<0)
            return new("invalid_delegation_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await AuthorizeAsync(caller,cmd.ScopeKey,cmd.OrganizationId,PrincipalCapabilityBoundary.ManageSubordinateAccess,ct);
        if(!auth.Allowed) return auth;
        var principal=await ReadPrincipal(cmd.ScopeKey,cmd.OrganizationId,ct);
        var target=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.TargetUserId,ct);
        if(principal?.LastEventId is not Guid accepted || target is null
            || principal.RecordedUserId==target.Id || principal.RecordedSubject is not string actor)
            return new("target_not_eligible");
        if(cmd.Grant && (!await ActiveUser(target.Id,target.ExternalSubject,ct)
            || (panel!="moon" && !await EligibleGrantMember(panel,cmd.OrganizationId,target.Id,ct))
            || (panel=="moon" && (moonRoleVerifier is null || !await moonRoleVerifier.IsActiveMoonAdminAsync(target.ExternalSubject,ct)))))
            return new("target_not_eligible");
        var correlation=cmd.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.delegation-command:"+correlation},0))",ct);
        if(await db.DelegatedCapabilityEvents.AsNoTracking().AnyAsync(e=>e.CorrelationId==correlation,ct))
            return new("command_already_recorded");
        var history=await ReadGrants(cmd.ScopeKey,target.Id,cmd.Operation,ct);
        if(history.Any(e=>e.TargetSubject!=target.ExternalSubject))return new("delegation_identity_mismatch");
        DelegatedCapabilityState state;
        try{state=DelegatedCapabilityHistory.Replay(cmd.ScopeKey,cmd.OrganizationId,target.Id,cmd.Operation,history);}
        catch(InvalidOperationException){return new("delegation_history_invalid");}
        catch(OverflowException){return new("delegation_history_invalid");}
        if(state.Revision!=cmd.ExpectedRevision) return new("delegation_revision_changed");
        if(state.Granted==cmd.Grant) return new("delegation_transition_invalid");
        var e=new DelegatedCapabilityEvent
        {
            ScopeKey=cmd.ScopeKey,OrganizationId=cmd.OrganizationId,TargetUserId=target.Id,TargetSubject=target.ExternalSubject,
            Operation=cmd.Operation,Revision=checked(state.Revision+1),PreviousEventId=state.LastEventId,
            Kind=cmd.Grant?DelegatedCapabilityHistory.Grant:DelegatedCapabilityHistory.Revoke,
            ActorAcceptanceEventId=accepted,ActorSubject=actor,CorrelationId=correlation,OccurredAtUtc=DateTimeOffset.UtcNow
        };
        db.DelegatedCapabilityEvents.Add(e);
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor,"identity.delegation.recorded","delegated_capability",
            e.Id.ToString(),correlation,OrganizationId:cmd.OrganizationId?.ToString(),AfterJson:JsonSerializer.Serialize(e)),ct);
        await tx.CommitAsync(ct);
        return new("applied",e.Revision);
    }

    private static string? Subject(ClaimsPrincipal caller,string panel)
    {
        if(caller.Identity?.IsAuthenticated!=true) return null;
        var role=panel switch{"moon"=>SystemRoles.SystemAdmin,"aineh"=>SystemRoles.ProductOwner,_=>SystemRoles.Supervisor};
        var roles=caller.FindAll("roles").Select(x=>x.Value).ToArray();
        var permitted=roles.Any(AccountRoleContract.IsStagedRole)
            ? StagedManager(caller,panel) is not null || IsAinehWorker(caller,panel)
            : caller.HasClaim("roles",role);
        var subjects=caller.FindAll("sub").Select(x=>x.Value).ToArray();
        return permitted && subjects.Length==1 && !string.IsNullOrWhiteSpace(subjects[0])
            && subjects[0].Length<=200 ? subjects[0] : null;
    }

    private static GovernedAccountKind? StagedManager(ClaimsPrincipal caller,string panel)
    {
        GovernedAccountKind? kind=panel switch
        {
            "aineh"=>GovernedAccountKind.CreativeHouseManager,
            "organization"=>GovernedAccountKind.OrganizationManager,
            _=>null
        };
        return kind is GovernedAccountKind value &&
            AccountRoleContract.MatchesBusinessRole(value,caller.FindAll("roles").Select(x=>x.Value))
            ? value : null;
    }

    private static bool IsAinehWorker(ClaimsPrincipal caller,string panel) =>
        panel=="aineh"&&AccountRoleContract.MatchesBusinessRole(
            GovernedAccountKind.InternalCreativeHouseUser,caller.FindAll("roles").Select(x=>x.Value));

    private async Task<Guid?> AinehWorkerMembership(Guid? org,Guid user,CancellationToken ct)
    {
        if(org is null)return null;
        // Exact single active membership across the whole account, not merely
        // one matching row hidden among conflicting active memberships.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\"={user} FOR UPDATE",ct);
        var rows=await (from m in db.Memberships.AsNoTracking()
            join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where m.UserId==user&&m.IsActive
            select new {m.Id,m.OrganizationId,m.RoleId,r.Code}).Take(2).ToListAsync(ct);
        return rows.Count==1&&rows[0].OrganizationId==org
            &&rows[0].RoleId==SystemRoles.CreativeHouseUserId
            &&rows[0].Code==AccountRoleContract.CreativeHouseUser?rows[0].Id:null;
    }

    private async Task<bool> EligibleGrantMember(string panel,Guid? org,Guid user,CancellationToken ct)
    {
        if(panel=="aineh"&&await HasStagedMembership(user,ct))
            return await AinehWorkerMembership(org,user,ct) is not null;
        return await MembershipId(panel,org,user,ct) is not null;
    }

    private Task<bool> HasStagedMembership(Guid user,CancellationToken ct) =>
        db.Memberships.AsNoTracking().AnyAsync(m=>m.UserId==user && m.IsActive &&
            (m.RoleId==SystemRoles.CreativeHouseManagerId || m.RoleId==SystemRoles.OrganizationManagerId
            || m.RoleId==SystemRoles.MoonInternalUserId || m.RoleId==SystemRoles.CreativeHouseUserId
            || m.RoleId==SystemRoles.OrganizationUserId),ct);

    private async Task<Guid?> StagedManagerMembership(string panel,Guid? org,Guid user,CancellationToken ct)
    {
        if(org is null || panel is not ("aineh" or "organization"))return null;
        var id=panel=="aineh"?SystemRoles.CreativeHouseManagerId:SystemRoles.OrganizationManagerId;
        var code=panel=="aineh"?AccountRoleContract.CreativeHouseManager:AccountRoleContract.OrganizationManager;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\"={user} AND \"OrganizationId\"={org} FOR UPDATE",ct);
        // Fail closed on ambiguous active memberships in the target context,
        // even if one of them matches the signed role.
        var rows=await (from m in db.Memberships.AsNoTracking()
            join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where m.UserId==user && m.OrganizationId==org && m.IsActive
            select new {m.Id,m.RoleId,r.Code}).Take(2).ToListAsync(ct);
        return rows.Count==1 && rows[0].RoleId==id && rows[0].Code==code ? rows[0].Id : null;
    }
    private async Task LockScope(string scope,CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:moon"},0))",ct);
        if(scope!="moon") await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:"+scope},0))",ct);
    }
    private async Task<bool> ContextReady(string scope,Guid? org,CancellationToken ct)
    {
        if(org is not Guid id) return scope=="moon";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={id} FOR UPDATE",ct);
        return scope=="aineh" ? await db.Organizations.AsNoTracking().CountAsync(x=>x.Type=="creative_house",ct)==1
            && await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==id && x.Type=="creative_house" && x.Status=="active",ct)
            : await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==id && x.Status=="active" && (x.Type=="emdad"||x.Type=="supervisor"),ct);
    }
    private async Task<bool> ActiveUser(Guid id,string subject,CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.users WHERE \"Id\"={id} FOR UPDATE",ct);
        return await db.Users.AsNoTracking().AnyAsync(x=>x.Id==id && x.ExternalSubject==subject && x.IsActive,ct);
    }
    private async Task<Guid?> MembershipId(string panel,Guid? org,Guid user,CancellationToken ct)
    {
        if(panel=="moon") return null;
        var roleId=panel=="aineh"?SystemRoles.ProductOwnerId:SystemRoles.SupervisorId;
        var roleCode=panel=="aineh"?SystemRoles.ProductOwner:SystemRoles.Supervisor;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\"={user} AND \"OrganizationId\"={org} AND \"RoleId\"={roleId} FOR UPDATE",ct);
        return await (from m in db.Memberships.AsNoTracking() join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where m.UserId==user && m.OrganizationId==org && m.IsActive && r.Id==roleId && r.Code==roleCode select (Guid?)m.Id)
            .SingleOrDefaultAsync(ct);
    }
    private async Task<RecordedPrincipalState?> ReadPrincipal(string scope,Guid? org,CancellationToken ct)
    {
        var rows=await db.PrincipalDesignationEvents.AsNoTracking().Where(x=>x.ScopeKey==scope).OrderBy(x=>x.Revision).ToListAsync(ct);
        try{return PrincipalDesignationHistory.Replay(scope,org,rows);}
        catch(InvalidOperationException){return null;}
        catch(OverflowException){return null;}
    }
    private Task<List<DelegatedCapabilityEvent>> ReadGrants(string scope,Guid user,string op,CancellationToken ct)=>
        db.DelegatedCapabilityEvents.AsNoTracking().Where(x=>x.ScopeKey==scope && x.TargetUserId==user && x.Operation==op)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
    private Task<bool> AuthorityInterrupted(Guid user,Guid? member,Guid? org,DateTimeOffset since,CancellationToken ct)
    {
        var u=user.ToString();var m=member?.ToString();var o=org?.ToString();
        return db.AuditEvents.AsNoTracking().AnyAsync(a=>a.OccurredAtUtc>=since &&
            ((a.SubjectType=="user" && a.SubjectId==u && a.Action=="identity.user.deactivated")
            || (m!=null && a.SubjectType=="membership" && a.SubjectId==m && a.Action=="identity.membership.deactivated")
            || (o!=null && a.SubjectType=="organization" && a.SubjectId==o && a.Action=="identity.organization.deactivated")),ct);
    }
}
