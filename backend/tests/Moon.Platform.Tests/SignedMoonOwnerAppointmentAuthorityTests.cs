using System.Security.Claims;
using System.Security.Cryptography;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class SignedMoonOwnerAppointmentAuthorityTests
{
    private sealed class Clock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }
    [Fact]
    public async Task OnlyPinnedOwnerSignatureForExactInstallationAndCommandIsAccepted()
    {
        using var owner=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var wrong=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now=DateTimeOffset.UtcNow;var at=now.ToUnixTimeSeconds();
        var command=new PrincipalDesignationCommand("moon",null,PrincipalDesignationOperations.Appoint,Guid.NewGuid(),0,Guid.NewGuid());
        var d=new MoonSignedOwnerDecision(Guid.NewGuid(),"fixture-owner","fixture-installation",command.Operation,
            command.TargetUserId,command.ExpectedRevision,command.CommandId,"09120000100",at-1,at+60,"");
        MoonSignedOwnerDecision Sign(MoonSignedOwnerDecision x,ECDsa key)=>x with
        {
            SignatureBase64=Convert.ToBase64String(key.SignData(SignedMoonOwnerAppointmentAuthority.SigningBytes(x),
                HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
        };
        var caller=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("roles",SystemRoles.SystemAdmin)},"fixture"));
        Task<VerifiedMoonOwnerAppointment?> Verify(MoonSignedOwnerDecision x,PrincipalDesignationCommand c)=>
            new SignedMoonOwnerAppointmentAuthority(owner.ExportSubjectPublicKeyInfo(),"fixture-owner","fixture-installation",x,new Clock(now))
                .VerifyAsync(caller,c,default);
        var signed=Sign(d,owner);
        Assert.Equal(d.DecisionId,(await Verify(signed,command))!.DecisionId);
        Assert.Null(await Verify(d,command));
        Assert.Null(await Verify(Sign(d,wrong),command));
        Assert.Null(await Verify(signed with{DesignatedMobile="09120000101"},command));
        Assert.Null(await Verify(signed,command with{ExpectedRevision=1}));
        Assert.Null(await Verify(signed,command with{TargetUserId=Guid.NewGuid()}));
        Assert.Null(await Verify(signed,command with{CommandId=Guid.NewGuid()}));
        Assert.Null(await Verify(signed,command with{Operation=PrincipalDesignationOperations.Replace}));
        Assert.Null(await Verify(signed,command with{ScopeKey="aineh",OrganizationId=Guid.NewGuid()}));
        Assert.Null(await Verify(Sign(d with{Audience="another-installation"},owner),command));
        Assert.Null(await Verify(Sign(d with{OwnerSubject="other-owner"},owner),command));
        Assert.Null(await Verify(Sign(d with{ExpiresUnixSeconds=at},owner),command));
        Assert.Null(await Verify(Sign(d with{NotBeforeUnixSeconds=at+1},owner),command));
        var revoke=command with{Operation=PrincipalDesignationOperations.Revoke};
        var removal=d with{Operation=revoke.Operation,DesignatedMobile=""};
        Assert.NotNull(await Verify(Sign(removal,owner),revoke));
        Assert.Null(await Verify(Sign(removal with{DesignatedMobile=d.DesignatedMobile},owner),revoke));
    }
}
