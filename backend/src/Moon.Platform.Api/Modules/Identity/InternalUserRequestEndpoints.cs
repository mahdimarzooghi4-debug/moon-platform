using System.Text.Json;
using Moon.Platform.Api.Common.Auditing;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed class InternalUserRequest
{
    public Guid Id { get; init; }
    public string Panel { get; init; } = "";
    public Guid? OrganizationId { get; init; }
    public string Mobile { get; init; } = "";
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? InitialOperationsJson { get; init; }
    public Guid? ApprovalAcceptanceEventId { get; init; }
    public string DefinedBy { get; init; } = "";
    public DateTimeOffset DefinedAtUtc { get; init; }
    public Guid? ApprovalCommandId { get; private set; }
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAtUtc { get; private set; }

    public DateTimeOffset? ProvisioningStartedAtUtc { get; internal set; }
    public Guid? KeycloakSubject { get; internal set; }
    public DateTimeOffset? DisabledAccountVerifiedAtUtc { get; internal set; }

    public Guid? ActivationUserId { get; internal set; }
    public DateTimeOffset? ActivatedAtUtc { get; internal set; }
    public DateTimeOffset? CancelledAtUtc { get; internal set; }

    internal void Approve(Guid commandId, string subject, DateTimeOffset now)
    {
        ApprovalCommandId = commandId;
        ApprovedBy = subject;
        ApprovedAtUtc = now;
    }
}

public sealed record DefineInternalUser(Guid CommandId, string? Mobile);
public sealed record DefineUnifiedAinehUser(Guid CommandId,string? Mobile,string? FirstName,string? LastName,string[]? Operations);
public sealed record DefineUnifiedMoonUser(Guid CommandId,string? Mobile,string? FirstName,string? LastName);
public sealed record ApproveInternalUser(Guid CommandId);
public sealed record DeactivateAinehUser(Guid CommandId);
public sealed record CancelAinehUserRequest(Guid CommandId);
public sealed record AinehManagedUser(string Id,Guid? UserId,string? FirstName,string? LastName,
    string? DisplayName,string? Mobile,string State,bool CanDeactivate,string[]? InitialOperations,bool CanCancel=false);
public sealed record AinehManagedUserPage(IReadOnlyList<AinehManagedUser> Items,bool HasNextPage,IReadOnlyList<string> Operations);
public sealed record InternalUserRequestView(Guid Id, string Mobile, string State,
    DateTimeOffset DefinedAtUtc, DateTimeOffset? ApprovedAtUtc,
    string? FirstName=null,string? LastName=null,Guid? UserId=null,
    string[]? InitialOperations=null,string? DisplayName=null);

public interface IInternalUserAccountCreation
{
    Task<Guid?> CreateDisabledInternalUserAsync(string mobile, CancellationToken ct);
    Task<bool> IsDisabledInternalUserAsync(Guid subject, string mobile, CancellationToken ct);
    Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,CancellationToken ct)
        => Task.FromResult<Guid?>(null);
    Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => CreateNamedDisabledInternalUserAsync(mobile,firstName,lastName,ct);
    Task<Guid?> FindNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => Task.FromResult<Guid?>(null);
    Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,CancellationToken ct)
        => Task.FromResult(false);
    Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => IsNamedDisabledInternalUserAsync(subject,mobile,firstName,lastName,ct);
    Task<bool> ActivateInternalUserAsync(Guid subject, string mobile, AccountApprovalTarget target, CancellationToken ct);
}

public static class InternalUserRequestEndpoints
{
    public static void MapInternalUserRequestEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/panel-access/{panel}/internal-user-requests").RequireAuthorization();
        group.MapGet("/", ListAsync);
        group.MapGet("/workspace", AinehWorkspaceAsync);
        group.MapPost("/users/{userId:guid}/deactivate", DeactivateAinehUserAsync);
        group.MapPost("/{id:guid}/cancel", CancelAinehRequestAsync);
        group.MapPost("/", DefineAsync);
        group.MapPost("/unified",
            (string panel,Guid? organizationId,DefineUnifiedAinehUser input,ClaimsPrincipal caller,HttpContext http,
                MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>
                CreateUnifiedAsync(panel,organizationId,input,caller,http,db,keycloak,ct));
        group.MapPost("/unified-moon",
            (string panel,Guid? organizationId,DefineUnifiedMoonUser input,ClaimsPrincipal caller,HttpContext http,
                MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>
                CreateUnifiedMoonAsync(panel,organizationId,input,caller,http,db,keycloak,ct));
        group.MapPost("/{id:guid}/approve", ApproveAsync);
        group.MapPost("/{id:guid}/provision-disabled",
            (string panel, Guid? organizationId, Guid id, ClaimsPrincipal caller, HttpContext http,
                MoonDbContext db, KeycloakAccountClient keycloak, CancellationToken ct) =>
                ProvisionDisabledAsync(panel, organizationId, id, caller, http, db, keycloak, ct));
        group.MapPost("/{id:guid}/activate",
            (string panel, Guid? organizationId, Guid id, ClaimsPrincipal caller, HttpContext http,
                MoonDbContext db, KeycloakAccountClient keycloak, CancellationToken ct) =>
                ActivateAsync(panel, organizationId, id, caller, http, db, keycloak, ct));
    }

    private static AccountApprovalTarget? Target(string panel) => panel switch
    {
        "moon" => AccountApprovalTarget.InternalMoonUser,
        "aineh" => AccountApprovalTarget.InternalCreativeHouseUser,
        "organization" => AccountApprovalTarget.InternalOrganizationUser,
        _ => null
    };

    private static async Task<string?> ManagerAsync(string panel, Guid? organizationId,
        ClaimsPrincipal caller, MoonDbContext db, CancellationToken ct)
    {
        if (Target(panel) is not AccountApprovalTarget target) return null;
        var subjects = caller.FindAll("sub").Select(c => c.Value).ToArray();
        if (subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]) || subjects[0].Length > 200)
            return null;
        var admission = await new AccountApprovalAdmission(db).AuthorizeAsync(caller, target, organizationId, ct);
        if (!admission.Allowed) return null;
        if (panel == "aineh" && await db.Organizations.CountAsync(o => o.Type == "creative_house", ct) != 1)
            return null;
        return subjects[0];
    }

    private static IQueryable<InternalUserRequest> InScope(MoonDbContext db, string panel, Guid? organizationId) =>
        db.InternalUserRequests.Where(r => r.Panel == panel && r.OrganizationId == organizationId);

    private static Task LockWritesAsync(MoonDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('moon.internal-user-request.write', 0))", ct);

    private static InternalUserRequestView View(InternalUserRequest row) =>
        new(row.Id, row.Mobile, State(row), row.DefinedAtUtc, row.ApprovedAtUtc,row.FirstName,row.LastName,
            row.ActivatedAtUtc is null?null:row.ActivationUserId);

    private static string State(InternalUserRequest row)
    {
        if (row.CancelledAtUtc is not null) return "cancelled";
        if (row.ActivatedAtUtc is not null) return "active";
        if (row.ActivationUserId is not null) return "activation_pending";
        if (row.ApprovalCommandId is null) return "defined";
        if (row.ProvisioningStartedAtUtc is null) return "approved_pending_provisioning";
        if (row.KeycloakSubject is null) return "creation_unconfirmed";
        return row.DisabledAccountVerifiedAtUtc is null ? "disabled_account_pending_verification" : "disabled_account_verified";
    }

    private static bool CanCancel(InternalUserRequest row)=>row.Panel=="aineh"&&HasUnifiedMetadata(row)&&
        row.CancelledAtUtc is null&&row.ActivationUserId is null&&row.ActivatedAtUtc is null;

    public static async Task<IResult> ListAsync(string panel, Guid? organizationId, int? page,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (page is < 1 or > 10000) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is null) return Results.Forbid();
        const int pageSize = 30;
        var rows = await InScope(db, panel, organizationId).AsNoTracking()
            .OrderByDescending(r => r.DefinedAtUtc).ThenBy(r => r.Id)
            .Skip(((page ?? 1) - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        if(panel=="aineh"&&organizationId is Guid house)
        {
            var items=new List<InternalUserRequestView>();
            foreach(var row in rows.Take(pageSize))
            {
                var view=View(row);
                string[]? initial=null;
                if(row.InitialOperationsJson is not null)
                {
                    try
                    {
                        var parsed=JsonSerializer.Deserialize<string[]>(row.InitialOperationsJson);
                        if(CanonicalOperations(parsed)==row.InitialOperationsJson)initial=parsed;
                    }
                    catch(JsonException){}
                }
                view=view with{InitialOperations=initial};
                if(row.ActivatedAtUtc is not null)
                {
                    var account=await db.Users.AsNoTracking().SingleOrDefaultAsync(u=>u.Id==row.ActivationUserId,ct);
                    var memberships=await (from m in db.Memberships.AsNoTracking()
                        join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
                        where m.UserId==row.ActivationUserId&&m.IsActive
                        select new{m.OrganizationId,m.RoleId,r.Code}).Take(2).ToListAsync(ct);
                    var exact=account is not null&&account.ExternalSubject==row.KeycloakSubject?.ToString("D")&&
                        memberships.Count==1&&memberships[0].OrganizationId==house&&
                        memberships[0].RoleId==SystemRoles.CreativeHouseUserId&&
                        memberships[0].Code==AccountRoleContract.CreativeHouseUser;
                    view=view with{State=exact&&account!.IsActive?"active":"inactive",
                        UserId=exact&&account!.IsActive?account.Id:null,DisplayName=account?.DisplayName};
                }
                items.Add(view);
            }
            await tx.CommitAsync(ct);
            return Results.Ok(new{items,hasNextPage=rows.Count>pageSize,operations=UnifiedAinehOperations});
        }
        if(panel=="moon"&&organizationId is null)
        {
            var items=new List<InternalUserRequestView>();
            foreach(var row in rows.Take(pageSize))
            {
                var view=View(row);
                if(row.ActivatedAtUtc is not null)
                {
                    var account=await db.Users.AsNoTracking().SingleOrDefaultAsync(u=>u.Id==row.ActivationUserId,ct);
                    var exact=account is not null&&account.ExternalSubject==row.KeycloakSubject?.ToString("D");
                    view=view with
                    {
                        State=exact?(account!.IsActive?"active":"inactive"):"account_unavailable",
                        UserId=exact?account!.Id:null,
                        DisplayName=exact?account!.DisplayName:null
                    };
                }
                items.Add(view);
            }
            await tx.CommitAsync(ct);
            return Results.Ok(new{items,hasNextPage=rows.Count>pageSize});
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new { items = rows.Take(pageSize).Select(View).ToArray(), hasNextPage = rows.Count > pageSize });
    }

    public static async Task<IResult> AinehWorkspaceAsync(string panel,Guid? organizationId,int? page,
        ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(panel!="aineh"||organizationId is not Guid org||org==Guid.Empty||page is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await ManagerAsync(panel,org,caller,db,ct) is not string actor)return Results.Forbid();
        await LockWritesAsync(db,ct);
        var principal=await db.Users.AsNoTracking().Where(u=>u.ExternalSubject==actor).Select(u=>u.Id).SingleAsync(ct);
        var requests=InScope(db,panel,org).AsNoTracking();
        var memberUserIds=PanelDelegationEndpoints.AinehWorkerUserIds(org,principal,db);
        const int pageSize=30;
        var requestKeys=requests.Select(r=>new{Id=r.Id,IsRequest=true});
        var memberKeys=memberUserIds.Where(userId=>!requests.Any(r=>r.ActivationUserId==userId))
            .Select(userId=>new{Id=userId,IsRequest=false});
        var keys=await requestKeys.Concat(memberKeys).OrderByDescending(k=>k.IsRequest).ThenBy(k=>k.Id)
            .Skip(((page??1)-1)*pageSize).Take(pageSize+1).ToListAsync(ct);
        var pageKeys=keys.Take(pageSize).ToArray();
        var requestIds=pageKeys.Where(k=>k.IsRequest).Select(k=>k.Id).ToArray();
        var recorded=await requests.Where(r=>requestIds.Contains(r.Id)).ToDictionaryAsync(r=>r.Id,ct);
        var userIds=pageKeys.Where(k=>!k.IsRequest).Select(k=>k.Id)
            .Concat(recorded.Values.Where(r=>r.ActivatedAtUtc is not null&&r.ActivationUserId.HasValue)
                .Select(r=>r.ActivationUserId!.Value)).Distinct().ToArray();
        var eligible=await PanelDelegationEndpoints.AinehWorkers(org,principal,userIds,db).ToListAsync(ct);
        if(eligible.GroupBy(m=>m.UserId).Any(g=>g.Count()!=1))return Results.Conflict();
        var byMember=eligible.ToDictionary(m=>m.UserId);
        var subjectRows=await db.Users.AsNoTracking().Where(u=>userIds.Contains(u.Id))
            .Select(u=>new{u.Id,u.ExternalSubject}).ToListAsync(ct);
        var subjects=subjectRows.ToDictionary(u=>u.Id,u=>u.ExternalSubject);
        await tx.CommitAsync(ct);

        // Keycloak enrichment is read-only and optional. A missing provider
        // response leaves the phone unknown; it never hides a persisted member.
        var mobiles=await keycloak.GetRegisteredMobilesAsync(subjects.Values,ct);
        var items=new List<AinehManagedUser>();
        foreach(var key in pageKeys)
        {
            if(key.IsRequest)
            {
                var row=recorded[key.Id];
                if(row.ActivatedAtUtc is null)
                {
                    string[]? initial=null;
                    if(HasUnifiedMetadata(row)&&row.DefinedBy==actor&&row.ApprovedBy==actor)
                        initial=await UnifiedOperationsAsync(row,actor,db,ct);
                    items.Add(new(row.Id.ToString("D"),null,row.FirstName,row.LastName,null,row.Mobile,
                        State(row),false,initial,CanCancel(row)));
                    continue;
                }
                var userId=row.ActivationUserId;
                if(userId is Guid id&&byMember.TryGetValue(id,out var member)
                    &&subjects.TryGetValue(id,out var subject)&&row.KeycloakSubject?.ToString("D")==subject)
                    items.Add(new(row.Id.ToString("D"),id,row.FirstName,row.LastName,member.DisplayName,row.Mobile,
                        member.Active?"active":"inactive",member.Active,null));
                else
                    items.Add(new(row.Id.ToString("D"),null,row.FirstName,row.LastName,null,row.Mobile,
                        "membership_unavailable",false,null));
                continue;
            }
            var legacyId=key.Id;
            if(!byMember.TryGetValue(legacyId,out var legacy)||!subjects.TryGetValue(legacyId,out var legacySubject))
                return Results.Conflict();
            items.Add(new(legacyId.ToString("D"),legacyId,null,null,legacy.DisplayName,
                mobiles.TryGetValue(legacySubject,out var mobile)?mobile:null,
                legacy.Active?"active":"inactive",legacy.Active,null));
        }
        return Results.Ok(new AinehManagedUserPage(items,keys.Count>pageSize,UnifiedAinehOperations));
    }

    // Terminal local cancellation, not a provider delete. A creation ACK may be
    // missing or in flight; keep its reservation/lineage and never activate it.
    public static async Task<IResult> CancelAinehRequestAsync(string panel,Guid? organizationId,Guid id,
        CancelAinehUserRequest input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(panel!="aineh"||organizationId is not Guid org||org==Guid.Empty||id==Guid.Empty||input.CommandId==Guid.Empty)
            return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await ManagerAsync(panel,org,caller,db,ct) is not string actor)return Results.Forbid();
        await LockWritesAsync(db,ct);
        if(await CurrentAcceptance(db,org,actor,ct) is not Guid acceptance)return Results.Forbid();
        var correlation=input.CommandId.ToString("D");
        var commandLock="moon.aineh-user-deactivation:"+correlation;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({commandLock},0))",ct);
        var row=await InScope(db,panel,org).SingleOrDefaultAsync(r=>r.Id==id,ct);
        if(row is null)return Results.NotFound();
        var prior=await db.AuditEvents.AsNoTracking().Where(e=>e.CorrelationId==correlation).ToListAsync(ct);
        if(prior.Count>0)
        {
            if(prior.Count!=1||prior[0].Action!="identity.internal_user_request.cancelled"||
               prior[0].SubjectType!="internal_user_request"||prior[0].SubjectId!=id.ToString("D")||
               prior[0].OrganizationId!=org.ToString()||row.CancelledAtUtc is null)
                return Results.Conflict(new{code="cancellation_command_reused"});
            await tx.CommitAsync(ct);
            return Results.Ok(new{code="already_applied",id,state="cancelled"});
        }
        // Once activation is prepared, the provider might already be enabled.
        // That distinct state requires reconciliation, not a local cancellation.
        if(!CanCancel(row))return Results.Conflict(new{code="cancellation_not_allowed"});
        var before=State(row);
        row.CancelledAtUtc=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor,"identity.internal_user_request.cancelled",
            "internal_user_request",id.ToString("D"),correlation,OrganizationId:org.ToString(),
            BeforeJson:JsonSerializer.Serialize(new{state=before}),
            AfterJson:JsonSerializer.Serialize(new{state="cancelled",acceptanceEventId=acceptance,providerAccountUnchanged=true,mobileReservationRetained=true}),
            IpAddress:http.Connection.RemoteIpAddress?.ToString()),ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{code="applied",id,state="cancelled"});
    }

    public static async Task<IResult> DeactivateAinehUserAsync(string panel,Guid? organizationId,Guid userId,
        DeactivateAinehUser input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(panel!="aineh"||organizationId is not Guid org||org==Guid.Empty||userId==Guid.Empty||input.CommandId==Guid.Empty)
            return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await ManagerAsync(panel,org,caller,db,ct) is not string actor)return Results.Forbid();
        await LockWritesAsync(db,ct);
        var correlation=input.CommandId.ToString("D");
        var commandLock="moon.aineh-user-deactivation:"+correlation;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({commandLock},0))",ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.users WHERE \"Id\"={userId} FOR UPDATE",ct);
        var target=await db.Users.SingleOrDefaultAsync(u=>u.Id==userId,ct);
        if(target is null)return Results.NotFound();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\"={userId} AND \"OrganizationId\"={org} FOR UPDATE",ct);
        var membershipRows=await (from m in db.Memberships
            join role in db.Roles on m.RoleId equals role.Id
            where m.UserId==userId&&m.OrganizationId==org&&m.RoleId==SystemRoles.CreativeHouseUserId
                &&role.Code==AccountRoleContract.CreativeHouseUser
            select m).ToListAsync(ct);
        if(membershipRows.Count!=1)return Results.NotFound();
        if(target.ExternalSubject==actor||!Guid.TryParseExact(target.ExternalSubject,"D",out _))return Results.NotFound();
        var membership=membershipRows[0];
        var activeMembershipIds=await db.Memberships.AsNoTracking().Where(m=>m.UserId==userId&&m.IsActive)
            .Select(m=>m.Id).Take(3).ToListAsync(ct);
        if(activeMembershipIds.Count>1||activeMembershipIds.Any(id=>id!=membership.Id))
            return Results.Conflict(new{code="membership_reconciliation_required"});
        var prior=await db.AuditEvents.AsNoTracking().Where(e=>e.CorrelationId==correlation).ToListAsync(ct);
        if(prior.Count>0)
        {
            var same=prior.Count==1&&prior[0].Action=="identity.membership.deactivated"
                &&prior[0].SubjectType=="membership"&&prior[0].SubjectId==membership.Id.ToString()
                &&prior[0].OrganizationId==org.ToString();
            if(!same)return Results.Conflict(new{code="deactivation_command_reused"});
            await tx.CommitAsync(ct);
            return Results.Ok(new{code="already_applied",userId,active=membership.IsActive});
        }
        var designationRows=await db.PrincipalDesignationEvents.AsNoTracking().Where(e=>e.ScopeKey=="aineh")
            .OrderBy(e=>e.Revision).ToListAsync(ct);
        RecordedPrincipalState principal;
        try{principal=PrincipalDesignationHistory.Replay("aineh",org,designationRows);}
        catch(InvalidOperationException){return Results.Conflict(new{code="principal_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="principal_history_invalid"});}
        if(principal.State!=PrincipalDesignationHistory.Accepted||principal.RecordedSubject!=actor
            ||principal.LastEventId is not Guid acceptance)return Results.Forbid();
        var history=await db.DelegatedCapabilityEvents.AsNoTracking()
            .Where(e=>e.ScopeKey=="aineh"&&e.TargetUserId==userId)
            .OrderBy(e=>e.Operation).ThenBy(e=>e.Revision).ToListAsync(ct);
        if(history.Any(e=>e.OrganizationId!=org||e.TargetSubject!=target.ExternalSubject))
            return Results.Conflict(new{code="delegation_history_invalid"});
        var now=DateTimeOffset.UtcNow;
        var revocations=new List<DelegatedCapabilityEvent>();
        foreach(var group in history.GroupBy(e=>e.Operation,StringComparer.Ordinal))
        {
            DelegatedCapabilityState state;
            try{state=DelegatedCapabilityHistory.Replay("aineh",org,userId,group.Key,group);}
            catch(InvalidOperationException){return Results.Conflict(new{code="delegation_history_invalid"});}
            catch(OverflowException){return Results.Conflict(new{code="delegation_history_invalid"});}
            if(!state.Granted)continue;
            if(state.Revision==int.MaxValue)return Results.Conflict(new{code="delegation_revision_exhausted"});
            var eventCorrelation=correlation+":"+group.Key;
            if(await db.DelegatedCapabilityEvents.AnyAsync(e=>e.CorrelationId==eventCorrelation,ct))
                return Results.Conflict(new{code="deactivation_command_reused"});
            var revoked=new DelegatedCapabilityEvent{ScopeKey="aineh",OrganizationId=org,TargetUserId=userId,
                TargetSubject=target.ExternalSubject,Operation=group.Key,Revision=state.Revision+1,
                PreviousEventId=state.LastEventId,Kind=DelegatedCapabilityHistory.Revoke,
                ActorAcceptanceEventId=acceptance,ActorSubject=actor,CorrelationId=eventCorrelation,OccurredAtUtc=now};
            db.DelegatedCapabilityEvents.Add(revoked);revocations.Add(revoked);
        }
        var before=membership.IsActive;
        membership.IsActive=false;
        await db.SaveChangesAsync(ct);
        var audit=new AuditWriter(db);
        foreach(var revoked in revocations)
            await audit.AppendAsync(new AuditWriteRequest(actor,"identity.delegation.recorded","delegated_capability",
                revoked.Id.ToString(),revoked.CorrelationId,OrganizationId:org.ToString(),
                AfterJson:JsonSerializer.Serialize(revoked)),ct);
        await audit.AppendAsync(new AuditWriteRequest(actor,"identity.membership.deactivated","membership",
            membership.Id.ToString(),correlation,OrganizationId:org.ToString(),
            BeforeJson:JsonSerializer.Serialize(new{isActive=before}),
            AfterJson:JsonSerializer.Serialize(new{isActive=false}),
            IpAddress:http.Connection.RemoteIpAddress?.ToString()),ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{code="applied",userId,active=false});
    }

    public static async Task<IResult> DefineAsync(string panel, Guid? organizationId, DefineInternalUser input,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var mobile = KeycloakAccountClient.NormalizeMobile(input.Mobile);
        if (input.CommandId == Guid.Empty || mobile is null) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string subject) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var existing = await db.InternalUserRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == input.CommandId, ct);
        if (existing is not null)
        {
            if (existing.CancelledAtUtc is not null || existing.Panel != panel || existing.OrganizationId != organizationId ||
                existing.DefinedBy != subject || existing.Mobile != mobile) return Results.Conflict();
            return Results.Ok(View(existing));
        }
        if (await db.InternalUserRequests.AnyAsync(r => r.Mobile == mobile, ct)) return Results.Conflict();
        var row = new InternalUserRequest
        {
            Id = input.CommandId,
            Panel = panel,
            OrganizationId = organizationId,
            Mobile = mobile,
            DefinedBy = subject,
            DefinedAtUtc = DateTimeOffset.UtcNow
        };
        db.InternalUserRequests.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }

    // Only the operations with mapped staged-worker project workspaces are
    // currently admitted by this onboarding contract. No manager-only grants.
    public static IReadOnlyList<string> UnifiedAinehOperations { get; }=Array.AsReadOnly(new[]{
        "project.approve_assign","project.reject","project.start.authorize","project.stop",
        "stage.performance.approve","stage.report.review","project.final_report.approve","project.revise"});
    private static string? Name(string? value)
    {
        var trimmed=value?.Trim();
        return trimmed is { Length: >0 and <=99 }&&!trimmed.Any(char.IsControl)?trimmed:null;
    }
    private static string? CanonicalOperations(string[]? operations)
    {
        if(operations is null||operations.Length>UnifiedAinehOperations.Count||
            operations.Any(x=>!UnifiedAinehOperations.Contains(x,StringComparer.Ordinal))||
            operations.Distinct(StringComparer.Ordinal).Count()!=operations.Length)return null;
        return JsonSerializer.Serialize(operations.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }
    private static bool HasUnifiedMetadata(InternalUserRequest row)=>
        row.FirstName is not null||row.LastName is not null||row.InitialOperationsJson is not null||row.ApprovalAcceptanceEventId is not null;

    // Called only inside the authority-locked transaction.
    private static async Task<Guid?> CurrentAcceptance(MoonDbContext db,Guid org,string actor,CancellationToken ct)
    {
        var history=await db.PrincipalDesignationEvents.AsNoTracking().Where(e=>e.ScopeKey=="aineh")
            .OrderBy(e=>e.Revision).ToListAsync(ct);
        try
        {
            var state=PrincipalDesignationHistory.Replay("aineh",org,history);
            return state.State==PrincipalDesignationHistory.Accepted&&state.RecordedSubject==actor?state.LastEventId:null;
        }
        catch(InvalidOperationException){return null;}
        catch(OverflowException){return null;}
    }
    private static async Task<string[]?> UnifiedOperationsAsync(InternalUserRequest row,string actor,MoonDbContext db,CancellationToken ct)
    {
        if(row.CancelledAtUtc is not null)return null;
        if(!HasUnifiedMetadata(row))return [];
        if(row.Panel=="moon")
            return row.OrganizationId is null&&row.FirstName is not null&&row.LastName is not null
                &&Name(row.FirstName)==row.FirstName&&Name(row.LastName)==row.LastName
                &&row.InitialOperationsJson is null&&row.ApprovalAcceptanceEventId is null?[]:null;
        if(row.Panel!="aineh"||row.OrganizationId is not Guid org||
            row.FirstName is null||row.LastName is null||Name(row.FirstName)!=row.FirstName||Name(row.LastName)!=row.LastName||
            row.InitialOperationsJson is null||row.ApprovalAcceptanceEventId is not Guid acceptance||
            await CurrentAcceptance(db,org,actor,ct)!=acceptance)return null;
        try
        {
            var operations=JsonSerializer.Deserialize<string[]>(row.InitialOperationsJson);
            return operations is not null&&CanonicalOperations(operations)==row.InitialOperationsJson?operations:null;
        }
        catch(JsonException){return null;}
    }
    public static async Task<IResult> DefineUnifiedAsync(string panel,Guid? organizationId,DefineUnifiedAinehUser input,
        ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var first=Name(input.FirstName);var last=Name(input.LastName);
        var mobile=KeycloakAccountClient.NormalizeMobile(input.Mobile);
        var operations=CanonicalOperations(input.Operations);
        if(panel!="aineh"||organizationId is not Guid org||org==Guid.Empty||input.CommandId==Guid.Empty||
            first is null||last is null||mobile is null||operations is null)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await ManagerAsync(panel,org,caller,db,ct) is not string actor)return Results.Forbid();
        await LockWritesAsync(db,ct);
        if(await CurrentAcceptance(db,org,actor,ct) is not Guid acceptance)return Results.Forbid();
        var existing=await db.InternalUserRequests.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==input.CommandId,ct);
        if(existing is not null)
        {
            if(existing.CancelledAtUtc is not null||existing.Panel!=panel||existing.OrganizationId!=org||existing.DefinedBy!=actor||
                existing.ApprovedBy!=actor||existing.ApprovalAcceptanceEventId!=acceptance||
                existing.Mobile!=mobile||existing.FirstName!=first||existing.LastName!=last||
                existing.InitialOperationsJson!=operations||existing.ApprovalCommandId!=input.CommandId)return Results.Conflict();
            return Results.Ok(View(existing));
        }
        if(await db.InternalUserRequests.AnyAsync(r=>r.Mobile==mobile||r.ApprovalCommandId==input.CommandId,ct))
            return Results.Conflict();
        var now=DateTimeOffset.UtcNow;
        var row=new InternalUserRequest{Id=input.CommandId,Panel=panel,OrganizationId=org,Mobile=mobile,
            FirstName=first,LastName=last,InitialOperationsJson=operations,ApprovalAcceptanceEventId=acceptance,
            DefinedBy=actor,DefinedAtUtc=now};
        row.Approve(input.CommandId,actor,now);
        db.InternalUserRequests.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }
    public static async Task<IResult> CreateUnifiedAsync(string panel,Guid? organizationId,DefineUnifiedAinehUser input,
        ClaimsPrincipal caller,HttpContext http,MoonDbContext db,IInternalUserAccountCreation provider,CancellationToken ct)
    {
        var defined=await DefineUnifiedAsync(panel,organizationId,input,caller,http,db,ct);
        if(defined is not IValueHttpResult { Value: InternalUserRequestView row }||
            defined is not IStatusCodeHttpResult { StatusCode: 200 })return defined;
        if(row.State=="active")return defined;
        db.ChangeTracker.Clear();
        if(row.State is not ("disabled_account_verified" or "activation_pending"))
        {
            var prepared=await ProvisionDisabledAsync(panel,organizationId,row.Id,caller,http,db,provider,ct);
            if(prepared is not IStatusCodeHttpResult { StatusCode: 200 })return prepared;
            db.ChangeTracker.Clear();
        }
        return await ActivateAsync(panel,organizationId,row.Id,caller,http,db,provider,ct);
    }

    public static async Task<IResult> DefineUnifiedMoonAsync(string panel,Guid? organizationId,DefineUnifiedMoonUser input,
        ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var first=Name(input.FirstName);var last=Name(input.LastName);
        var mobile=KeycloakAccountClient.NormalizeMobile(input.Mobile);
        if(panel!="moon"||organizationId is not null||input.CommandId==Guid.Empty||first is null||last is null||mobile is null)
            return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await ManagerAsync(panel,null,caller,db,ct) is not string actor)return Results.Forbid();
        await LockWritesAsync(db,ct);
        var existing=await db.InternalUserRequests.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==input.CommandId,ct);
        if(existing is not null)
        {
            if(existing.CancelledAtUtc is not null||existing.Panel!="moon"||existing.OrganizationId is not null||
                existing.DefinedBy!=actor||existing.ApprovedBy!=actor||existing.ApprovalCommandId!=input.CommandId||
                existing.Mobile!=mobile||existing.FirstName!=first||existing.LastName!=last||
                existing.InitialOperationsJson is not null||existing.ApprovalAcceptanceEventId is not null)
                return Results.Conflict();
            return Results.Ok(View(existing));
        }
        if(await db.InternalUserRequests.AnyAsync(r=>r.Mobile==mobile||r.ApprovalCommandId==input.CommandId,ct))
            return Results.Conflict();
        var now=DateTimeOffset.UtcNow;
        var row=new InternalUserRequest
        {
            Id=input.CommandId,Panel="moon",OrganizationId=null,Mobile=mobile,
            FirstName=first,LastName=last,DefinedBy=actor,DefinedAtUtc=now
        };
        row.Approve(input.CommandId,actor,now);
        db.InternalUserRequests.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }

    public static async Task<IResult> CreateUnifiedMoonAsync(string panel,Guid? organizationId,DefineUnifiedMoonUser input,
        ClaimsPrincipal caller,HttpContext http,MoonDbContext db,IInternalUserAccountCreation provider,CancellationToken ct)
    {
        var defined=await DefineUnifiedMoonAsync(panel,organizationId,input,caller,http,db,ct);
        if(defined is not IValueHttpResult { Value: InternalUserRequestView row }||
            defined is not IStatusCodeHttpResult { StatusCode: 200 })return defined;
        if(row.State=="active")return defined;
        db.ChangeTracker.Clear();
        if(row.State is not ("disabled_account_verified" or "activation_pending"))
        {
            var prepared=await ProvisionDisabledAsync(panel,organizationId,row.Id,caller,http,db,provider,ct);
            if(prepared is not IStatusCodeHttpResult { StatusCode: 200 })return prepared;
            db.ChangeTracker.Clear();
        }
        return await ActivateAsync(panel,organizationId,row.Id,caller,http,db,provider,ct);
    }

    public static async Task<IResult> ApproveAsync(string panel, Guid? organizationId, Guid id, ApproveInternalUser input,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (input.CommandId == Guid.Empty || id == Guid.Empty) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string subject) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var row = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (row is null) return Results.NotFound();
        if (row.CancelledAtUtc is not null) return Results.Conflict();
        if (row.ApprovalCommandId is not null)
            return row.ApprovalCommandId == input.CommandId && row.ApprovedBy == subject
                ? Results.Ok(View(row)) : Results.Conflict();
        if (await db.InternalUserRequests.AnyAsync(r => r.ApprovalCommandId == input.CommandId, ct))
            return Results.Conflict();
        row.Approve(input.CommandId, subject, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }

    public static async Task<IResult> ProvisionDisabledAsync(string panel, Guid? organizationId, Guid id,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, IInternalUserAccountCreation provider,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty) return Results.BadRequest();

        InternalUserRequest row;
        bool startCreation;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string manager) return Results.Forbid();
            await LockWritesAsync(db, ct);
            var current = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
            if (current is null) return Results.NotFound();
            if (current.ApprovalCommandId is null || current.ApprovedBy != manager||
                await UnifiedOperationsAsync(current,manager,db,ct) is null) return Results.Conflict();

            if (current.ActivationUserId is not null) return Results.Conflict(View(current));
            row = current;
            startCreation = row.ProvisioningStartedAtUtc is null;
            if (startCreation)
            {
                row.ProvisioningStartedAtUtc = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }

        try
        {
            var requestMarkerRequired = HasUnifiedMetadata(row) && row.KeycloakSubject is null;
            if (row.KeycloakSubject is null)
            {
                if (HasUnifiedMetadata(row))
                {
                    // Re-submit with the same request marker. Keycloak's unique username
                    // constraint makes concurrent retries single-account; a 409 is only
                    // reconciled when the exact account carries this request's marker.
                    var created = await provider.CreateNamedDisabledInternalUserAsync(
                        row.Mobile,row.FirstName!,row.LastName!,row.Id,ct);
                    if (created is Guid createdSubject && createdSubject != Guid.Empty)
                    {
                        row.KeycloakSubject = createdSubject;
                        await db.SaveChangesAsync(CancellationToken.None);
                    }
                    else
                    {
                        var recovered = await provider.FindNamedDisabledInternalUserAsync(
                            row.Mobile,row.FirstName!,row.LastName!,row.Id,ct);
                        if (recovered is not Guid recoveredSubject || recoveredSubject == Guid.Empty)
                            return Results.Conflict(View(row));
                        row.KeycloakSubject = recoveredSubject;
                        await db.SaveChangesAsync(CancellationToken.None);
                    }
                }
                else
                {
                    // Preserve the legacy one-shot provisioning contract. It has no
                    // request marker and therefore cannot safely reconcile an uncertain ACK.
                    if (!startCreation) return Results.Conflict(View(row));
                    var created = await provider.CreateDisabledInternalUserAsync(row.Mobile,ct);
                    if (created is null || created == Guid.Empty) return Results.Conflict(View(row));
                    row.KeycloakSubject = created;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
            }
            if (row.KeycloakSubject is not Guid subject) return Results.Conflict(View(row));
            var verified = HasUnifiedMetadata(row)
                ? requestMarkerRequired
                    ? await provider.IsNamedDisabledInternalUserAsync(subject,row.Mobile,row.FirstName!,row.LastName!,row.Id,ct)
                    : await provider.IsNamedDisabledInternalUserAsync(subject,row.Mobile,row.FirstName!,row.LastName!,ct)
                : await provider.IsDisabledInternalUserAsync(subject,row.Mobile,ct);
            if (!verified) return Results.Conflict(View(row));

            row.DisabledAccountVerifiedAtUtc ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(View(row));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    public static async Task<IResult> ActivateAsync(string panel, Guid? organizationId, Guid id,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, IInternalUserAccountCreation provider,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty || Target(panel) is not AccountApprovalTarget target) return Results.BadRequest();

        Guid providerSubject;
        Guid userId;
        string mobile;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string manager) return Results.Forbid();
            await LockWritesAsync(db, ct);
            var row = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
            if (row is null) return Results.NotFound();
            if (row.ApprovedBy != manager || row.DisabledAccountVerifiedAtUtc is null ||
                row.KeycloakSubject is not Guid subject||
                await UnifiedOperationsAsync(row,manager,db,ct) is null) return Results.Conflict(View(row));
            if (row.ActivatedAtUtc is not null) return Results.Ok(View(row));

            var externalSubject = subject.ToString("D");
            var user = await db.Users.SingleOrDefaultAsync(u => u.ExternalSubject == externalSubject, ct);
            if (row.ActivationUserId is null)
            {
                if (user is not null) return Results.Conflict(View(row));
                user = new AppUser { ExternalSubject = externalSubject, IsActive = false,
                    DisplayName=HasUnifiedMetadata(row)?row.FirstName+" "+row.LastName:null };
                db.Users.Add(user);
                row.ActivationUserId = user.Id;
                await db.SaveChangesAsync(ct);
            }
            else if (user is null || user.Id != row.ActivationUserId || user.IsActive ||
                await db.Memberships.AnyAsync(m => m.UserId == user.Id, ct))
            {
                return Results.Conflict(View(row));
            }

            providerSubject = subject;
            userId = user.Id;
            mobile = row.Mobile;
            await tx.CommitAsync(ct);
        }

        try
        {
            if (!await provider.ActivateInternalUserAsync(providerSubject, mobile, target, ct))
                return Results.Conflict();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Recheck authority after the external write, and read fresh account
        // state after releasing the first transaction and its locks.
        db.ChangeTracker.Clear();
        await using var final = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string approver) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var current = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (current is null || current.ApprovedBy != approver || current.ActivationUserId != userId ||
            current.KeycloakSubject != providerSubject || current.Mobile != mobile) return Results.Conflict();
        var initial=await UnifiedOperationsAsync(current,approver,db,ct);
        if(initial is null)return Results.Conflict(View(current));
        if (current.ActivatedAtUtc is not null) return Results.Ok(View(current));

        var pending = await db.Users.SingleOrDefaultAsync(u => u.Id == userId &&
            u.ExternalSubject == providerSubject.ToString("D"), ct);
        if (pending is null || pending.IsActive || await db.Memberships.AnyAsync(m => m.UserId == userId, ct))
            return Results.Conflict(View(current));
        var definition = AccountRoleContract.ResolveApprovalTarget(target)!;
        var roleId = target switch
        {
            AccountApprovalTarget.InternalCreativeHouseUser => SystemRoles.CreativeHouseUserId,
            AccountApprovalTarget.InternalOrganizationUser => SystemRoles.OrganizationUserId,
            _ => SystemRoles.MoonInternalUserId
        };
        if (!await db.Roles.AnyAsync(r => r.Id == roleId && r.Code == definition.RoleCode, ct))
            return Results.Conflict(View(current));

        if (organizationId is Guid org)
            db.Memberships.Add(new Membership { UserId = userId, OrganizationId = org, RoleId = roleId });

        var activatedAt=DateTimeOffset.UtcNow;
        var grants=new List<DelegatedCapabilityEvent>();
        if(HasUnifiedMetadata(current))
        {
            if(pending.DisplayName!=current.FirstName+" "+current.LastName)
                return Results.Conflict(View(current));
            if(current.Panel=="aineh")
            {
                if(current.OrganizationId is not Guid house||current.ApprovalAcceptanceEventId is not Guid accepted||
                    await db.DelegatedCapabilityEvents.AnyAsync(e=>e.TargetUserId==userId,ct))
                    return Results.Conflict(View(current));
                foreach(var operation in initial)
                {
                    var e=new DelegatedCapabilityEvent{ScopeKey="aineh",OrganizationId=house,TargetUserId=userId,
                        TargetSubject=pending.ExternalSubject,Operation=operation,Revision=1,Kind=DelegatedCapabilityHistory.Grant,
                        ActorAcceptanceEventId=accepted,ActorSubject=approver,CorrelationId=current.Id.ToString("D")+":"+operation,
                        OccurredAtUtc=activatedAt};
                    db.DelegatedCapabilityEvents.Add(e);grants.Add(e);
                }
            }
            else if(current.Panel=="moon")
            {
                if(current.OrganizationId is not null||current.InitialOperationsJson is not null
                    ||current.ApprovalAcceptanceEventId is not null)
                    return Results.Conflict(View(current));
            }
            else return Results.Conflict(View(current));
        }
        pending.IsActive = true;
        current.ActivatedAtUtc = activatedAt;
        await db.SaveChangesAsync(ct);
        foreach(var grant in grants)
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(approver,"identity.delegation.recorded","delegated_capability",
                grant.Id.ToString(),grant.CorrelationId,OrganizationId:organizationId?.ToString(),AfterJson:JsonSerializer.Serialize(grant)),ct);
        await final.CommitAsync(ct);
        return Results.Ok(View(current));
    }
}
