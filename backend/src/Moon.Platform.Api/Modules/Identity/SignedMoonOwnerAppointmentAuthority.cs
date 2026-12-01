using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

namespace Moon.Platform.Api.Modules.Identity;

// Candidate owner trust adapter, deliberately not registered or exposed over HTTP.
// Public key, owner identity and installation audience must be pinned by the actual
// platform owner via a separately approved private operational process.
public sealed record MoonSignedOwnerDecision(Guid DecisionId,string OwnerSubject,string Audience,
    string Operation,Guid TargetUserId,int ExpectedRevision,Guid CommandId,string DesignatedMobile,
    long NotBeforeUnixSeconds,long ExpiresUnixSeconds,string SignatureBase64);

public sealed class SignedMoonOwnerAppointmentAuthority : IMoonOwnerAppointmentAuthority
{
    private readonly byte[] publicKey;
    private readonly string ownerSubject,audience;
    private readonly MoonSignedOwnerDecision decision;
    private readonly TimeProvider clock;
    public SignedMoonOwnerAppointmentAuthority(byte[] pinnedPublicKey,string pinnedOwnerSubject,
        string installationAudience,MoonSignedOwnerDecision decision,TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(pinnedPublicKey);
        if(string.IsNullOrWhiteSpace(pinnedOwnerSubject)||pinnedOwnerSubject.Length>200
            ||string.IsNullOrWhiteSpace(installationAudience)||installationAudience.Length>200)
            throw new ArgumentException("Explicit owner and installation binding required.");
        using var key=ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(pinnedPublicKey,out var read);
        if(read!=pinnedPublicKey.Length||key.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7")
            throw new ArgumentException("Exact P-256 public key required.");
        publicKey=pinnedPublicKey.ToArray();ownerSubject=pinnedOwnerSubject;audience=installationAudience;
        this.decision=decision??throw new ArgumentNullException(nameof(decision));
        this.clock=clock??throw new ArgumentNullException(nameof(clock));
    }
    // Fixed, versioned canonical format: an ordered UTF-8 JSON string array.
    // The operator signing tool must use these exact bytes.
    public static byte[] SigningBytes(MoonSignedOwnerDecision d)=>JsonSerializer.SerializeToUtf8Bytes(new[]{
        "moon-owner-decision:v1",d.DecisionId.ToString("D"),d.OwnerSubject,d.Audience,"moon",
        d.Operation,d.TargetUserId.ToString("D"),d.ExpectedRevision.ToString(CultureInfo.InvariantCulture),
        d.CommandId.ToString("D"),d.DesignatedMobile,d.NotBeforeUnixSeconds.ToString(CultureInfo.InvariantCulture),
        d.ExpiresUnixSeconds.ToString(CultureInfo.InvariantCulture)});
    public Task<VerifiedMoonOwnerAppointment?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand command,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var d=decision;var now=clock.GetUtcNow().ToUnixTimeSeconds();
        // The signed owner authorization, not any role or claim of the submitter,
        // is the trust source. The operator transport itself is not implemented.
        if(command.ScopeKey!="moon"||command.OrganizationId is not null||d.OwnerSubject!=ownerSubject||d.Audience!=audience
            ||d.DecisionId==Guid.Empty||d.TargetUserId==Guid.Empty||d.CommandId==Guid.Empty||d.ExpectedRevision<0
            ||d.Operation!=command.Operation||d.TargetUserId!=command.TargetUserId
            ||d.ExpectedRevision!=command.ExpectedRevision||d.CommandId!=command.CommandId
            ||d.Operation is not (PrincipalDesignationOperations.Appoint or PrincipalDesignationOperations.Replace or PrincipalDesignationOperations.Revoke)
            ||d.NotBeforeUnixSeconds<0||d.ExpiresUnixSeconds<=d.NotBeforeUnixSeconds||now<d.NotBeforeUnixSeconds||now>=d.ExpiresUnixSeconds
            ||(d.Operation==PrincipalDesignationOperations.Revoke?d.DesignatedMobile!="":KeycloakAccountClient.NormalizeMobile(d.DesignatedMobile) is null)
            ||d.SignatureBase64 is not {Length:88})
            return Task.FromResult<VerifiedMoonOwnerAppointment?>(null);
        try
        {
            var signature=Convert.FromBase64String(d.SignatureBase64);
            if(signature.Length!=64||Convert.ToBase64String(signature)!=d.SignatureBase64)
                return Task.FromResult<VerifiedMoonOwnerAppointment?>(null);
            using var key=ECDsa.Create();key.ImportSubjectPublicKeyInfo(publicKey,out _);
            if(key.VerifyData(SigningBytes(d),signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return Task.FromResult<VerifiedMoonOwnerAppointment?>(new(d.DecisionId,d.OwnerSubject,d.DesignatedMobile));
        }
        catch(FormatException){}
        catch(CryptographicException){}
        return Task.FromResult<VerifiedMoonOwnerAppointment?>(null);
    }
}
