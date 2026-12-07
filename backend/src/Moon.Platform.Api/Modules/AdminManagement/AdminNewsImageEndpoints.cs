using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.AdminManagement;

public static class AdminNewsImageEndpoints
{
    private const long MaxNewsImageBytes = 8L * 1024L * 1024L;
    private static readonly HashSet<string> AllowedImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    public static IEndpointRouteBuilder MapAdminNewsImageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints
            .MapGroup("/api/v1/admin/management/content/news")
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin);

        admin.MapGet("/{id}/image", async Task<IResult> (
            string id,
            MoonDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var item = await dbContext.Set<AdminNewsArticle>()
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (item?.ImageData is null || item.ImageData.Length == 0 || string.IsNullOrWhiteSpace(item.ImageContentType))
            {
                return Results.NotFound();
            }

            return Results.File(item.ImageData, item.ImageContentType, fileDownloadName: null, enableRangeProcessing: false);
        });

        admin.MapPut("/{id}/image", async Task<IResult> (
            string id,
            HttpRequest request,
            ClaimsPrincipal principal,
            HttpContext context,
            MoonDbContext dbContext,
            IAuditWriter auditWriter,
            CancellationToken cancellationToken) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { code = "news_image_required", message = "Upload the news image as multipart/form-data." });
            }

            var form = await request.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length <= 0)
            {
                return Results.BadRequest(new { code = "news_image_required", message = "News image file is required." });
            }
            if (file.Length > MaxNewsImageBytes)
            {
                return Results.BadRequest(new { code = "news_image_too_large", message = "News image must be 8 MB or smaller." });
            }
            if (!AllowedImageTypes.Contains(file.ContentType))
            {
                return Results.BadRequest(new { code = "news_image_invalid_type", message = "News image must be JPEG, PNG, or WebP." });
            }

            var item = await dbContext.Set<AdminNewsArticle>().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (item is null) return Results.NotFound(new { code = "news_not_found" });

            var before = JsonSerializer.Serialize(new
            {
                item.ImageFileName,
                item.ImageContentType,
                item.ImageSize
            });

            await using var stream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(stream, cancellationToken);
            var optimized = await DisplayImageOptimizer.OptimizeAsync(stream.ToArray(), file.ContentType, file.FileName, DisplayImageKind.News, cancellationToken);
            if (optimized is null)
                return Results.BadRequest(new { code = "news_image_invalid_data", message = "A valid, static JPEG, PNG or WebP within the supported image dimensions is required." });
            item.ImageFileName = optimized.FileName;
            item.ImageContentType = optimized.ContentType;
            item.ImageSize = optimized.Data.LongLength;
            item.ImageData = optimized.Data;
            item.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            var after = JsonSerializer.Serialize(new
            {
                item.ImageFileName,
                item.ImageContentType,
                item.ImageSize
            });
            await auditWriter.AppendAsync(new AuditWriteRequest(
                RequireActor(principal),
                "admin.content.news.image.save",
                "news",
                id,
                context.TraceIdentifier,
                null,
                null,
                before,
                after,
                context.Connection.RemoteIpAddress?.ToString()), cancellationToken);

            return Results.Ok(new
            {
                newsId = id,
                fileName = item.ImageFileName,
                contentType = item.ImageContentType,
                size = item.ImageSize,
                updatedAtUtc = item.UpdatedAtUtc
            });
        });

        admin.MapDelete("/{id}/image", async Task<IResult> (
            string id,
            ClaimsPrincipal principal,
            HttpContext context,
            MoonDbContext dbContext,
            IAuditWriter auditWriter,
            CancellationToken cancellationToken) =>
        {
            var item = await dbContext.Set<AdminNewsArticle>().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (item is null) return Results.NotFound(new { code = "news_not_found" });
            if (item.ImageData is null || item.ImageData.Length == 0) return Results.NoContent();

            var before = JsonSerializer.Serialize(new
            {
                item.ImageFileName,
                item.ImageContentType,
                item.ImageSize
            });
            item.ImageFileName = null;
            item.ImageContentType = null;
            item.ImageSize = null;
            item.ImageData = null;
            item.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            await auditWriter.AppendAsync(new AuditWriteRequest(
                RequireActor(principal),
                "admin.content.news.image.delete",
                "news",
                id,
                context.TraceIdentifier,
                null,
                null,
                before,
                null,
                context.Connection.RemoteIpAddress?.ToString()), cancellationToken);
            return Results.NoContent();
        });

        var publicContent = endpoints.MapGroup("/api/v1/public/content/news");
        publicContent.MapGet("/{id}/image", async Task<IResult> (
            string id,
            MoonDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var item = await dbContext.Set<AdminNewsArticle>()
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == id && x.Status == "published", cancellationToken);
            if (item?.ImageData is null || item.ImageData.Length == 0 || string.IsNullOrWhiteSpace(item.ImageContentType))
            {
                return Results.NotFound();
            }

            return Results.File(item.ImageData, item.ImageContentType, fileDownloadName: null, enableRangeProcessing: false);
        });


        // Additional images use stable numbered slots; the original image stays the cover.
        var galleryAdmin = endpoints.MapGroup("/api/v1/admin/management/content/news/{id}/gallery")
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin)
            .AddEndpointFilter<ActiveMoonAdminFilter>();
        galleryAdmin.MapGet("", async (string id, MoonDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Set<AdminNewsGalleryImage>().AsNoTracking()
                .Where(x => x.NewsId == id).OrderBy(x => x.Slot)
                .Select(x => new { x.Slot, x.FileName }).ToListAsync(ct)));
        galleryAdmin.MapGet("/{slot:int}", async Task<IResult> (string id, int slot, MoonDbContext db, CancellationToken ct) =>
        {
            var image = await db.Set<AdminNewsGalleryImage>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.NewsId == id && x.Slot == slot, ct);
            return image is null ? Results.NotFound() : Results.File(image.Data, image.ContentType);
        });
        galleryAdmin.MapPut("/{slot:int}", async Task<IResult> (string id, int slot, HttpRequest request,
            ClaimsPrincipal principal, HttpContext context, MoonDbContext db, IAuditWriter audit, CancellationToken ct) =>
        {
            if (slot is < 2 or > 6 || !request.HasFormContentType)
                return Results.BadRequest(new { code = "invalid_news_gallery_slot" });
            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (form.Files.Count != 1 || file is null || file.Length <= 0 ||
                file.Length > MaxNewsImageBytes || !AllowedImageTypes.Contains(file.ContentType))
                return Results.BadRequest(new { code = "invalid_news_gallery_image" });
            if (!await db.Set<AdminNewsArticle>().AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
            await using var stream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(stream, ct);
            var optimized = await DisplayImageOptimizer.OptimizeAsync(stream.ToArray(), file.ContentType, file.FileName, DisplayImageKind.News, ct);
            if (optimized is null) return Results.BadRequest(new { code = "invalid_news_gallery_image" });
            var images = db.Set<AdminNewsGalleryImage>();
            var image = await images.SingleOrDefaultAsync(x => x.NewsId == id && x.Slot == slot, ct);
            var before = image is null ? null : JsonSerializer.Serialize(new { image.Slot, image.FileName, image.ContentType });
            if (image is null) { image = new AdminNewsGalleryImage { NewsId = id, Slot = slot }; images.Add(image); }
            image.FileName = optimized.FileName;
            image.ContentType = optimized.ContentType;
            image.Data = optimized.Data;
            await db.SaveChangesAsync(ct);
            await audit.AppendAsync(new AuditWriteRequest(RequireActor(principal), "admin.content.news.gallery.save", "news", id,
                context.TraceIdentifier, BeforeJson: before,
                AfterJson: JsonSerializer.Serialize(new { image.Slot, image.FileName, image.ContentType }),
                IpAddress: context.Connection.RemoteIpAddress?.ToString()), ct);
            return Results.Ok(new { image.Slot, image.FileName });
        });
        galleryAdmin.MapDelete("/{slot:int}", async Task<IResult> (string id, int slot, ClaimsPrincipal principal,
            HttpContext context, MoonDbContext db, IAuditWriter audit, CancellationToken ct) =>
        {
            if (slot is < 2 or > 6) return Results.BadRequest();
            var images = db.Set<AdminNewsGalleryImage>();
            var image = await images.SingleOrDefaultAsync(x => x.NewsId == id && x.Slot == slot, ct);
            if (image is null) return Results.NoContent();
            var before = JsonSerializer.Serialize(new { image.Slot, image.FileName, image.ContentType });
            images.Remove(image);
            await db.SaveChangesAsync(ct);
            await audit.AppendAsync(new AuditWriteRequest(RequireActor(principal), "admin.content.news.gallery.delete", "news", id,
                context.TraceIdentifier, BeforeJson: before, IpAddress: context.Connection.RemoteIpAddress?.ToString()), ct);
            return Results.NoContent();
        });
        publicContent.MapGet("/{id}/gallery", async Task<IResult> (string id, MoonDbContext db, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!await db.Set<AdminNewsArticle>().AnyAsync(x => x.Id == id && x.Status == "published", ct)) return Results.NotFound();
            return Results.Ok(await db.Set<AdminNewsGalleryImage>().AsNoTracking()
                .Where(x => x.NewsId == id && db.Set<AdminNewsArticle>().Any(n => n.Id == x.NewsId && n.Status == "published"))
                .OrderBy(x => x.Slot).Select(x => new { x.Slot }).ToListAsync(ct));
        });
        publicContent.MapGet("/{id}/gallery/{slot:int}", async Task<IResult> (string id, int slot, MoonDbContext db, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var image = await db.Set<AdminNewsGalleryImage>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.NewsId == id && x.Slot == slot &&
                    db.Set<AdminNewsArticle>().Any(n => n.Id == x.NewsId && n.Status == "published"), ct);
            return image is null ? Results.NotFound() : Results.File(image.Data, image.ContentType);
        });

        return endpoints;
    }

    private static string RequireActor(ClaimsPrincipal principal)
    {
        var actor = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(actor)) throw new InvalidOperationException("Authenticated identity is missing the required 'sub' claim.");
        return actor;
    }
}
