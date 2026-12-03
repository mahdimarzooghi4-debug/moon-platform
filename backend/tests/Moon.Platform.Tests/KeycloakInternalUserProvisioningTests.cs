using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class KeycloakInternalUserProvisioningTests
{
    private sealed class Handler(
        Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
            => send(request,ct);
    }

    private static HttpResponseMessage Json(HttpStatusCode status,string value) => new(status)
    {
        Content=new StringContent(value,Encoding.UTF8,"application/json")
    };

    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string,string?>
        {
            ["KeycloakProvisioning:Authority"]="https://keycloak.test/realms/moon",
            ["KeycloakProvisioning:ClientSecret"]="test-secret"
        }).Build();

    [Fact]
    public async Task NamedDisabledAccountCanBeRecoveredOnlyByItsExactRequestMarker()
    {
        var subject=Guid.NewGuid();
        var requestId=Guid.NewGuid();
        const string mobile="09120000123";
        const string firstName="نام";
        const string lastName="خانوادگی";
        var accountJson=JsonSerializer.Serialize(new
        {
            id=subject.ToString("D"),username=mobile,firstName,lastName,enabled=false,
            requiredActions=Array.Empty<string>(),
            attributes=new Dictionary<string,string[]>
            {
                ["moonInternalUserRequestId"]=[requestId.ToString("D")]
            }
        });
        var detailReads=0;
        var handler=new Handler(async (request,ct)=>
        {
            var uri=request.RequestUri!;
            if(uri.AbsolutePath.EndsWith("/protocol/openid-connect/token",StringComparison.Ordinal))
                return Json(HttpStatusCode.OK,"""{"access_token":"test-token"}""");
            if(request.Method==HttpMethod.Post&&uri.AbsolutePath=="/admin/realms/moon/users")
            {
                using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var marker=body.RootElement.GetProperty("attributes").GetProperty("moonInternalUserRequestId");
                Assert.Equal(requestId.ToString("D"),marker[0].GetString());
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Headers={Location=new Uri("https://keycloak.test/admin/realms/moon/users/"+subject.ToString("D"))}
                };
            }
            if(request.Method==HttpMethod.Get&&uri.AbsolutePath=="/admin/realms/moon/users"
                &&uri.Query.Contains("username="+mobile,StringComparison.Ordinal)
                &&uri.Query.Contains("exact=true",StringComparison.Ordinal))
                return Json(HttpStatusCode.OK,"["+accountJson+"]");
            if(request.Method==HttpMethod.Get&&uri.AbsolutePath.EndsWith("/"+subject.ToString("D"),StringComparison.Ordinal))
            {
                detailReads++;
                return Json(HttpStatusCode.OK,accountJson);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client=new KeycloakAccountClient(new HttpClient(handler),Configuration());
        var provider=(IInternalUserAccountCreation)client;
        var created=await provider.CreateNamedDisabledInternalUserAsync(mobile,firstName,lastName,requestId,default);
        Assert.Equal(subject,created);
        var recovered=await provider.FindNamedDisabledInternalUserAsync(mobile,firstName,lastName,requestId,default);
        Assert.Equal(subject,recovered);
        Assert.True(await provider.IsNamedDisabledInternalUserAsync(subject,mobile,firstName,lastName,requestId,default));
        Assert.Equal(2,detailReads);
    }

    [Fact]
    public async Task ExistingSameMobileAccountWithoutTheRequestMarkerIsNotRecovered()
    {
        var subject=Guid.NewGuid();
        var requestId=Guid.NewGuid();
        const string mobile="09120000123";
        var accountJson=JsonSerializer.Serialize(new
        {
            id=subject.ToString("D"),username=mobile,firstName="نام",lastName="خانوادگی",enabled=false,
            requiredActions=Array.Empty<string>(),
            attributes=new Dictionary<string,string[]>
            {
                ["moonInternalUserRequestId"]=[Guid.NewGuid().ToString("D")]
            }
        });
        var detailReads=0;
        var handler=new Handler((request,ct)=>
        {
            var uri=request.RequestUri!;
            if(uri.AbsolutePath.EndsWith("/protocol/openid-connect/token",StringComparison.Ordinal))
                return Task.FromResult(Json(HttpStatusCode.OK,"""{"access_token":"test-token"}"""));
            if(request.Method==HttpMethod.Get&&uri.AbsolutePath=="/admin/realms/moon/users")
                return Task.FromResult(Json(HttpStatusCode.OK,"["+accountJson+"]"));
            if(request.Method==HttpMethod.Get&&uri.AbsolutePath.EndsWith("/"+subject.ToString("D"),StringComparison.Ordinal))
            {
                detailReads++;
                return Task.FromResult(Json(HttpStatusCode.OK,accountJson));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var client=new KeycloakAccountClient(new HttpClient(handler),Configuration());
        var provider=(IInternalUserAccountCreation)client;
        var recovered=await provider.FindNamedDisabledInternalUserAsync(mobile,"نام","خانوادگی",requestId,default);
        Assert.Null(recovered);
        Assert.Equal(0,detailReads);
    }
}
