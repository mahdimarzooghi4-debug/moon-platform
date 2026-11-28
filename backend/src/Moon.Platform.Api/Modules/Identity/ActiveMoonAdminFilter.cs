using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using System.Security.Claims;

namespace Moon.Platform.Api.Modules.Identity;

// Minimum admission for existing administration routes, not evidence of
// principal designation, legal authority or a sensitive operation grant.
public sealed class ActiveMoonAdminFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        var principal = http.User;
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.SystemAdmin))
            return Results.Forbid();

        var db = http.RequestServices.GetRequiredService<MoonDbContext>();
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.ExternalSubject == subject && x.IsActive, http.RequestAborted))
            return Results.Forbid();

        return await next(context);
    }
}
