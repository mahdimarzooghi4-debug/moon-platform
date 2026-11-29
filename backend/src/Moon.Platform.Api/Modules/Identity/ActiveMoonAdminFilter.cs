using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// Legacy central-admin routes are principal-only until each operation has an
// explicit delegated-capability contract. The Moon position lock is held for
// the complete request so revocation/replacement cannot race an admitted action.
public sealed class ActiveMoonAdminFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        var db = http.RequestServices.GetRequiredService<MoonDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.ReadCommitted, http.RequestAborted);
        // PostgreSQL REPEATABLE READ could pin a snapshot before the advisory
        // lock finishes waiting. READ COMMITTED observes committed revocation
        // in the authorization queries issued after the lock is acquired.
        var authorization = await new ScopedCapabilityService(db).AuthorizeAsync(
            http.User, "moon", null, PrincipalCapabilityBoundary.ManageSubordinateAccess, http.RequestAborted);
        if (!authorization.Allowed)
            return Results.Forbid();

        // Keep the principal-position advisory lock until the endpoint has
        // completed its reads/mutations and any append-only audit writes.
        var result = await next(context);
        await transaction.CommitAsync(http.RequestAborted);
        return result;
    }
}
