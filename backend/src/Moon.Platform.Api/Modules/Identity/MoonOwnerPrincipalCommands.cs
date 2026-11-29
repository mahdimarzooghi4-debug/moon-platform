using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// Trusted integration contract only. Implementations must independently verify an
// owner decision bound to the EXACT command. Never adapt HTTP boolean/role claims.
public sealed record VerifiedMoonOwnerAppointment(Guid DecisionId,string OwnerSubject,string DesignatedMobile);
public interface IMoonOwnerAppointmentAuthority
{
    Task<VerifiedMoonOwnerAppointment?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand command,CancellationToken ct);
}
public interface IMoonPrincipalTargetAccount
{
    // Authoritative enabled account with live system_admin role and canonical mobile.
    Task<string?> ReadEligibleMobileAsync(string subject,CancellationToken ct);
}

// Versioned keyed commitment; never persist raw designated mobile or a guessable
// unkeyed mobile hash. The deployment must supply a durable private key (>=32 bytes).
// No key generation/configuration fallback, HTTP endpoint, or production wiring here.
public sealed class MoonOwnerAppointmentBinding
{
    private const string Prefix="moon-owner-appointment:v1:";
    private readonly byte[] key;
    public MoonOwnerAppointmentBinding(byte[] key)
    {
        if(key is null||key.Length<32)throw new ArgumentException("A private binding key is required.",nameof(key));
        this.key=key.ToArray();
    }
    public string? Create(Guid decisionId,Guid targetId,string subject,Guid commandId,string mobile)
    {
        if(decisionId==Guid.Empty||targetId==Guid.Empty||commandId==Guid.Empty
            ||string.IsNullOrWhiteSpace(subject)||subject.Length>200
            ||KeycloakAccountClient.NormalizeMobile(mobile) is null)return null;
        var data=JsonSerializer.SerializeToUtf8Bytes(new[]{"moon-owner-appointment:v1",decisionId.ToString("D"),
            targetId.ToString("D"),subject,commandId.ToString("D"),mobile});
        return Prefix+decisionId.ToString("D")+":"+Convert.ToHexString(HMACSHA256.HashData(key,data)).ToLowerInvariant();
    }
    public bool Matches(PrincipalDesignationEvent appointment,string mobile)
    {
        if(appointment.ScopeKey!="moon"||appointment.OrganizationId is not null||appointment.Kind!=PrincipalDesignationKinds.Appointed
            ||!Guid.TryParseExact(appointment.CorrelationId,"D",out var commandId)
            ||!appointment.EvidenceRef.StartsWith(Prefix,StringComparison.Ordinal))return false;
        var parts=appointment.EvidenceRef[Prefix.Length..].Split(':');
        if(parts.Length!=2||!Guid.TryParseExact(parts[0],"D",out var decisionId)||parts[1].Length!=64)return false;
        var expected=Create(decisionId,appointment.TargetUserId,appointment.TargetSubject,commandId,mobile);
        return expected is not null&&CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(appointment.EvidenceRef));
    }
}

// Bounded internal owner lifecycle and acceptance path. Uses the existing
// principal history and transaction/global lock. No new role, table or endpoint.
// Owner operator transport and production trust provisioning remain separate.
public sealed record MoonOwnerPrincipalChangeResult(PrincipalCommandResult Result,Guid? RevocationId,string? OnlineSessionCleanup);
public sealed class MoonOwnerPrincipalCommands(MoonDbContext db,MoonOwnerAppointmentBinding binding,
    IMoonOwnerAppointmentAuthority owner,IMoonPrincipalTargetAccount accounts,IPrincipalSessionVerifier sessions)
{
    public Task<PrincipalCommandResult> AppointAsync(ClaimsPrincipal caller,Guid targetId,int revision,Guid commandId,CancellationToken ct=default)=>
        new PrincipalDesignationCommands(db,new OwnerVerifier(db,binding,owner,accounts))
            .ExecuteAsync(caller,new("moon",null,PrincipalDesignationOperations.Appoint,targetId,revision,commandId),ct);
    public Task<PrincipalCommandResult> AcceptAsync(ClaimsPrincipal caller,Guid targetId,int revision,Guid commandId,CancellationToken ct=default)=>
        AcceptPendingAsync(db,binding,sessions,caller,targetId,revision,commandId,ct);

    // Acceptance is independent of the owner command transport. It can only
    // consume an existing valid owner-bound pending appointment.
    internal static Task<PrincipalCommandResult> AcceptPendingAsync(MoonDbContext db,MoonOwnerAppointmentBinding binding,
        IPrincipalSessionVerifier sessions,ClaimsPrincipal caller,Guid targetId,int revision,Guid commandId,CancellationToken ct=default)=>
        new PrincipalDesignationCommands(db,new MobileVerifier(db,binding,sessions))
            .ExecuteAsync(caller,new("moon",null,PrincipalDesignationOperations.Accept,targetId,revision,commandId),ct);

    public async Task<MoonOwnerPrincipalChangeResult> ChangeAsync(ClaimsPrincipal caller,string operation,
        Guid targetId,int revision,Guid commandId,IPrincipalOnlineSessionTerminator terminator,CancellationToken ct=default)
    {
        if(operation is not (PrincipalDesignationOperations.Revoke or PrincipalDesignationOperations.Replace))
            return new(new("invalid_command"),null,null);
        var result=await new PrincipalDesignationCommands(db,new OwnerVerifier(db,binding,owner,accounts))
            .ExecuteAsync(caller,new("moon",null,operation,targetId,revision,commandId),ct);
        if(!result.Succeeded)return new(result,null,null);
        // Local revocation is committed independently of the remote session cleanup.
        var correlation=commandId.ToString("D");
        var revoked=await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync(x=>
            x.ScopeKey=="moon"&&x.CorrelationId==correlation&&x.Kind==PrincipalDesignationKinds.Revoked,ct);
        var cleanup=await new PrincipalOnlineSessionTermination(db,terminator).ReconcileAsync(revoked.Id,ct);
        return new(result,revoked.Id,cleanup);
    }

    private static string? Claim(ClaimsPrincipal caller,string name)
    {
        var values=caller.FindAll(name).Select(x=>x.Value).ToArray();
        return values.Length==1&&!string.IsNullOrWhiteSpace(values[0])?values[0]:null;
    }
    private static async Task<AppUser?> ActiveTarget(MoonDbContext db,Guid target,CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.users WHERE \"Id\"={target} FOR UPDATE",ct);
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==target&&x.IsActive,ct);
    }
    private sealed class OwnerVerifier(MoonDbContext db,MoonOwnerAppointmentBinding binding,
        IMoonOwnerAppointmentAuthority owner,IMoonPrincipalTargetAccount accounts):IPrincipalCommandEvidenceVerifier
    {
        public async Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand cmd,CancellationToken ct)
        {
            if(db.Database.CurrentTransaction is null||cmd.ScopeKey!="moon"||cmd.OrganizationId is not null
                ||cmd.Operation is not (PrincipalDesignationOperations.Appoint or PrincipalDesignationOperations.Replace or PrincipalDesignationOperations.Revoke))return null;
            var proof=await owner.VerifyAsync(caller,cmd,ct);
            if(proof is null||proof.DecisionId==Guid.Empty||string.IsNullOrWhiteSpace(proof.OwnerSubject)
                ||proof.OwnerSubject.Length>200)return null;
            // Every signed owner decision is single-use across all owner transitions.
            var appointmentPrefix="moon-owner-appointment:v1:"+proof.DecisionId.ToString("D")+":";
            var revokePrefix="moon-owner-revocation:v1:"+proof.DecisionId.ToString("D")+":";
            if(await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(x=>x.ScopeKey=="moon"
                &&(x.EvidenceRef.StartsWith(appointmentPrefix)||x.EvidenceRef.StartsWith(revokePrefix)),ct))return null;
            if(cmd.Operation==PrincipalDesignationOperations.Revoke)
            {
                if(proof.DesignatedMobile!="")return null;
                // The exact target and revision are verified by the owner adapter
                // and the existing transaction service, including inactive targets.
                return new(proof.OwnerSubject,revokePrefix+cmd.CommandId.ToString("D"),true,false,false);
            }
            if(KeycloakAccountClient.NormalizeMobile(proof.DesignatedMobile) is null)return null;
            var target=await ActiveTarget(db,cmd.TargetUserId,ct);
            if(target is null||await accounts.ReadEligibleMobileAsync(target.ExternalSubject,ct)!=proof.DesignatedMobile)return null;
            var evidence=binding.Create(proof.DecisionId,target.Id,target.ExternalSubject,cmd.CommandId,proof.DesignatedMobile);
            return evidence is null?null:new(proof.OwnerSubject,evidence,true,false,false);
        }
    }
    private sealed class MobileVerifier(MoonDbContext db,MoonOwnerAppointmentBinding binding,IPrincipalSessionVerifier sessions):IPrincipalCommandEvidenceVerifier
    {
        public async Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand cmd,CancellationToken ct)
        {
            if(db.Database.CurrentTransaction is null||cmd.ScopeKey!="moon"||cmd.OrganizationId is not null
                ||cmd.Operation!=PrincipalDesignationOperations.Accept||caller.Identity?.IsAuthenticated!=true
                ||!caller.HasClaim("roles",SystemRoles.SystemAdmin)||Claim(caller,"sub") is not string subject
                ||Claim(caller,"sid") is not string sid||!KeycloakAccountClient.IsOpaqueSessionId(sid))return null;
            var target=await ActiveTarget(db,cmd.TargetUserId,ct);
            if(target is null||target.ExternalSubject!=subject)return null;
            var rows=await db.PrincipalDesignationEvents.AsNoTracking().Where(x=>x.ScopeKey=="moon").OrderBy(x=>x.Revision).ToListAsync(ct);
            RecordedPrincipalState state;
            try{state=PrincipalDesignationHistory.Replay("moon",null,rows);}
            catch(InvalidOperationException){return null;}
            catch(OverflowException){return null;}
            if(state.State!=PrincipalDesignationHistory.Pending||state.RecordedUserId!=target.Id
                ||state.RecordedSubject!=subject||state.Revision!=cmd.ExpectedRevision||rows.Count==0)return null;
            var appointment=rows[^1];
            var userId=target.Id.ToString();
            if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="user"&&x.SubjectId==userId
                &&x.Action=="identity.user.deactivated"&&x.OccurredAtUtc>=appointment.OccurredAtUtc,ct))return null;
            var mobile=await sessions.ReadCurrentMobileAsync(subject,sid,SystemRoles.SystemAdmin,ct);
            if(mobile is null||!binding.Matches(appointment,mobile))return null;
            var evidence=PrincipalMobileEvidence.Verify(caller,subject,mobile,appointment.OccurredAtUtc,DateTimeOffset.UtcNow);
            if(evidence is null||await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(x=>
                x.Kind==PrincipalDesignationKinds.Accepted&&x.EvidenceRef==evidence,ct))return null;
            return new(subject,evidence,false,false,true);
        }
    }
}
