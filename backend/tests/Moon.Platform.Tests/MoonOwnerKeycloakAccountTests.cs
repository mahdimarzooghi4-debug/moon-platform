using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class MoonOwnerKeycloakAccountTests
{
    private sealed class FakeKeycloak(Guid subject):HttpMessageHandler
    {
        public bool Enabled=true,RealmRole=true,HasSession=true;
        public string Mobile="09120000100";
        public int SessionQueries;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            object? value=null;
            if(path.EndsWith("/protocol/openid-connect/token",StringComparison.Ordinal))value=new{access_token="fixture-only"};
            else if(path.EndsWith("/role-mappings/realm/composite",StringComparison.Ordinal))
                value=new[]{new{name=SystemRoles.SystemAdmin,clientRole=!RealmRole}};
            else if(path.EndsWith("/sessions",StringComparison.Ordinal))
            {
                SessionQueries++;
                value=HasSession?new[]{new{id="opaque-session",userId=subject.ToString("D"),clients=new Dictionary<string,string>{{"fixture-client","moon-web"}}}}:Array.Empty<object>();
            }
            else if(path.EndsWith("/users/"+subject.ToString("D"),StringComparison.Ordinal))
                value=new{id=subject.ToString("D"),enabled=Enabled,username=Mobile};
            return Task.FromResult(value is null?new HttpResponseMessage(HttpStatusCode.NotFound):
                new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(value),Encoding.UTF8,"application/json")});
        }
    }
    [Fact]
    public async Task MoonAppointmentChecksLiveAccountAndAcceptanceRequiresExactSession()
    {
        var id=Guid.NewGuid();var handler=new FakeKeycloak(id);
        using var http=new HttpClient(handler);
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["KeycloakProvisioning:Authority"]="https://fixture.invalid/realms/moon",
            ["KeycloakProvisioning:ClientId"]="fixture-only",
            ["KeycloakProvisioning:ClientSecret"]="fixture-only"
        }).Build();
        var client=new KeycloakAccountClient(http,configuration);var subject=id.ToString("D");
        Assert.Equal(handler.Mobile,await client.ReadEligibleMobileAsync(subject,default));
        Assert.Equal(0,handler.SessionQueries);
        Assert.Equal(handler.Mobile,await client.ReadCurrentMobileAsync(subject,"opaque-session",SystemRoles.SystemAdmin,default));
        Assert.Null(await client.ReadCurrentMobileAsync(subject,"other-session",SystemRoles.SystemAdmin,default));
        Assert.Null(await client.ReadCurrentMobileAsync(subject,"",SystemRoles.SystemAdmin,default));
        handler.HasSession=false;
        Assert.Null(await client.ReadCurrentMobileAsync(subject,"opaque-session",SystemRoles.SystemAdmin,default));
        Assert.Equal(handler.Mobile,await client.ReadEligibleMobileAsync(subject,default));
        handler.RealmRole=false;Assert.Null(await client.ReadEligibleMobileAsync(subject,default));
        handler.RealmRole=true;handler.Enabled=false;Assert.Null(await client.ReadEligibleMobileAsync(subject,default));
        handler.Enabled=true;handler.Mobile="not-mobile";Assert.Null(await client.ReadEligibleMobileAsync(subject,default));
    }
}
