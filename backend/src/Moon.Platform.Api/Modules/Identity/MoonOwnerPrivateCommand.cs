using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// One-shot private operator process, not an HTTP API. A signed decision is
// independently authorized by the pinned owner key; shell access alone is not
// sufficient. No host, worker or migration runs in this mode.
public static class MoonOwnerPrivateCommand
{
    private const int MaxInput=8192;
    private static readonly JsonSerializerOptions InputOptions=new()
    {
        PropertyNameCaseInsensitive=false,
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    internal static MoonOwnerAppointmentBinding? ReadBinding(IConfiguration configuration,string enabledKey)
    {
        if(!string.Equals(configuration[enabledKey],"true",StringComparison.OrdinalIgnoreCase)
            ||configuration["MoonOwnerPrincipal:BindingKeyBase64"] is not {Length:>=44 and <=88} encoded)return null;
        byte[] key;
        try{key=Convert.FromBase64String(encoded);}
        catch(FormatException){return null;}
        try
        {
            return key.Length>=32&&key.Length<=64&&Convert.ToBase64String(key)==encoded
                ?new MoonOwnerAppointmentBinding(key):null;
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    internal static MoonSignedOwnerDecision? Parse(string raw)
    {
        try
        {
            using var json=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=4});
            if(json.RootElement.ValueKind!=JsonValueKind.Object)return null;
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in json.RootElement.EnumerateObject())
                if(!names.Add(property.Name))return null;
            // All twelve fields must be explicitly present, including signed
            // revision zero and an empty mobile for removal.
            if(names.Count!=12)return null;
            return JsonSerializer.Deserialize<MoonSignedOwnerDecision>(raw,InputOptions);
        }
        catch(JsonException){return null;}
        catch(NotSupportedException){return null;}
    }
    public static async Task<int> RunAsync(MoonDbContext db,KeycloakAccountClient keycloak,
        IConfiguration configuration,TextReader input,TextWriter output,TimeProvider clock,CancellationToken ct)
    {
        async Task<int> Fail(string code)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(new{code}));
            return 1;
        }
        var binding=ReadBinding(configuration,"MoonOwnerPrincipal:OperatorEnabled");
        var ownerSubject=configuration["MoonOwnerPrincipal:OwnerSubject"];
        var audience=configuration["MoonOwnerPrincipal:InstallationAudience"];
        var publicKeyText=configuration["MoonOwnerPrincipal:OwnerPublicKeySpkiBase64"];
        if(binding is null||string.IsNullOrWhiteSpace(ownerSubject)||ownerSubject.Length>200
            ||string.IsNullOrWhiteSpace(audience)||audience.Length>200
            ||publicKeyText is not {Length:>0 and <=512})return await Fail("operator_not_configured");
        if(ReferenceEquals(input,Console.In)&&!Console.IsInputRedirected)return await Fail("private_redirected_input_required");
        var buffer=new char[MaxInput+1];int length=0;
        while(length<buffer.Length)
        {
            var read=await input.ReadAsync(buffer.AsMemory(length),ct);
            if(read==0)break;
            length+=read;
        }
        if(length==0||length>MaxInput)return await Fail("invalid_decision");
        var decision=Parse(new string(buffer,0,length));
        Array.Clear(buffer);
        if(decision is null)return await Fail("invalid_decision");
        SignedMoonOwnerAppointmentAuthority authority;
        try
        {
            var key=Convert.FromBase64String(publicKeyText);
            if(Convert.ToBase64String(key)!=publicKeyText)return await Fail("operator_not_configured");
            authority=new(key,ownerSubject,audience,decision,clock);
        }
        catch(ArgumentException){return await Fail("operator_not_configured");}
        catch(FormatException){return await Fail("operator_not_configured");}
        catch(CryptographicException){return await Fail("operator_not_configured");}
        // The signed envelope is verified again inside the globally locked
        // transaction by OwnerVerifier. Do not treat this precheck as authority.
        var caller=new ClaimsPrincipal(new ClaimsIdentity());
        var command=new PrincipalDesignationCommand("moon",null,decision.Operation,decision.TargetUserId,
            decision.ExpectedRevision,decision.CommandId);
        if(await authority.VerifyAsync(caller,command,ct) is null)return await Fail("authority_not_verified");
        try
        {
            var service=new MoonOwnerPrincipalCommands(db,binding,authority,keycloak,keycloak);
            if(command.Operation==PrincipalDesignationOperations.Appoint)
            {
                var result=await service.AppointAsync(caller,command.TargetUserId,command.ExpectedRevision,command.CommandId,ct);
                if(!result.Succeeded)return await Fail(result.Code);
                await output.WriteLineAsync(JsonSerializer.Serialize(new{code=result.Code,
                    revision=result.RecordedState!.Revision,state=result.RecordedState.State}));
                return 0;
            }
            var changed=await service.ChangeAsync(caller,command.Operation,command.TargetUserId,
                command.ExpectedRevision,command.CommandId,keycloak,ct);
            if(!changed.Result.Succeeded)return await Fail(changed.Result.Code);
            await output.WriteLineAsync(JsonSerializer.Serialize(new{code=changed.Result.Code,
                revision=changed.Result.RecordedState!.Revision,state=changed.Result.RecordedState.State,
                revocationId=changed.RevocationId,onlineSessionCleanup=changed.OnlineSessionCleanup}));
            return changed.OnlineSessionCleanup is "verified_online_sessions" or "already_verified"?0:2;
        }
        catch(Exception) when(!ct.IsCancellationRequested)
        {
            // Do not print the input, secrets, mobile, signature, or exception.
            // A commit may already exist; inspect exact command history before retry.
            return await Fail("operator_result_unconfirmed_inspect_history");
        }
    }
}
