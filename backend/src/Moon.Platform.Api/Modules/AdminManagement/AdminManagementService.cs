using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.AdminManagement;

public interface IAdminManagementService
{
    Task<IReadOnlyList<AdminOrganizationProfileView>> ListOrganizationProfilesAsync(CancellationToken cancellationToken = default);
    Task<AdminOrganizationProfileView?> GetOrganizationProfileAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<AdminOrganizationProfileView?> SaveOrganizationProfileAsync(Guid organizationId, SaveAdminOrganizationProfileRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminManagedProjectView>> ListProjectsAsync(CancellationToken cancellationToken = default);
    Task<AdminManagedProjectView?> GetProjectAsync(string id, CancellationToken cancellationToken = default);
    Task<AdminManagedProjectView?> SaveProjectAsync(string id, SaveAdminManagedProjectRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminNewsArticleView>> ListNewsAsync(bool publishedOnly, CancellationToken cancellationToken = default);
    Task<AdminNewsArticleView> SaveNewsAsync(SaveAdminNewsRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<bool> DeleteNewsAsync(string id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<AdminHeroVideoMetaView?> GetHeroMetaAsync(CancellationToken cancellationToken = default);
    Task<AdminHeroVideo?> GetHeroAsync(CancellationToken cancellationToken = default);
    Task<AdminHeroVideoMetaView> SaveHeroAsync(string fileName, string contentType, byte[] data, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<bool> DeleteHeroAsync(string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminTrustedCompanyView>> ListTrustedCompaniesAsync(bool publishedOnly, CancellationToken cancellationToken = default);
    Task<AdminTrustedCompanyView> SaveTrustedCompanyAsync(int? id, SaveAdminTrustedCompanyRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<bool> DeleteTrustedCompanyAsync(int id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<AdminTrustedCompanyLogoMeta> SaveTrustedCompanyLogoAsync(int id, string fileName, string contentType, byte[] data, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<AdminTrustedCompanyLogo?> GetTrustedCompanyLogoAsync(int id, bool publishedOnly, CancellationToken cancellationToken = default);
    Task<bool> DeleteTrustedCompanyLogoAsync(int id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);
}

public sealed class AdminManagementService(MoonDbContext dbContext, IAuditWriter auditWriter) : IAdminManagementService
{
    private DbSet<AdminOrganizationProfile> OrganizationProfiles => dbContext.Set<AdminOrganizationProfile>();
    private DbSet<AdminManagedProject> ManagedProjects => dbContext.Set<AdminManagedProject>();
    private DbSet<AdminNewsArticle> NewsArticles => dbContext.Set<AdminNewsArticle>();
    private DbSet<AdminHeroVideo> HeroVideos => dbContext.Set<AdminHeroVideo>();
    private DbSet<AdminTrustedCompany> TrustedCompanies => dbContext.Set<AdminTrustedCompany>();

    private static readonly string[] SampleNewsIds = ["news-impact-1404", "news-startups", "news-funding"];

    public async Task<IReadOnlyList<AdminOrganizationProfileView>> ListOrganizationProfilesAsync(CancellationToken cancellationToken = default) =>
        await OrganizationProfiles.AsNoTracking()
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Select(x => ToView(x))
            .ToListAsync(cancellationToken);

    public async Task<AdminOrganizationProfileView?> GetOrganizationProfileAsync(Guid organizationId, CancellationToken cancellationToken = default)
    {
        var item = await OrganizationProfiles.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId, cancellationToken);
        return item is null ? null : ToView(item);
    }

    public async Task<AdminOrganizationProfileView?> SaveOrganizationProfileAsync(Guid organizationId, SaveAdminOrganizationProfileRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var organization = await dbContext.Organizations.SingleOrDefaultAsync(x => x.Id == organizationId, cancellationToken);
        if (organization is null || organization.Type != "startup") return null;

        var item = await OrganizationProfiles.SingleOrDefaultAsync(x => x.OrganizationId == organizationId, cancellationToken);
        var before = item is null ? null : JsonSerializer.Serialize(ToView(item));
        if (item is null)
        {
            item = new AdminOrganizationProfile { OrganizationId = organizationId };
            OrganizationProfiles.Add(item);
        }

        item.Name = Required(request.Name, 200, nameof(request.Name));
        item.Manager = Limit(request.Manager, 200);
        item.Mobile = Limit(request.Mobile, 32);
        item.ActivityArea = Limit(request.ActivityArea, 300);
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        organization.Name = item.Name;
        await dbContext.SaveChangesAsync(cancellationToken);

        var view = ToView(item);
        await AuditAsync("admin.startup.profile.update", "organization", organizationId.ToString(), actorSubject, correlationId, ipAddress, before, JsonSerializer.Serialize(view), organizationId.ToString(), null, cancellationToken);
        return view;
    }

    public async Task<IReadOnlyList<AdminManagedProjectView>> ListProjectsAsync(CancellationToken cancellationToken = default)
    {
        return await ManagedProjects.AsNoTracking().OrderBy(x => x.Id).Select(x => ToView(x)).ToListAsync(cancellationToken);
    }

    public async Task<AdminManagedProjectView?> GetProjectAsync(string id, CancellationToken cancellationToken = default)
    {
        var item = await ManagedProjects.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return item is null ? null : ToView(item);
    }

    public Task<AdminManagedProjectView?> SaveProjectAsync(string id, SaveAdminManagedProjectRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
        => Task.FromException<AdminManagedProjectView?>(new UnauthorizedAccessException("Legacy administrative project mutation is retired."));

    public async Task<IReadOnlyList<AdminNewsArticleView>> ListNewsAsync(bool publishedOnly, CancellationToken cancellationToken = default)
    {
        // A public read must never delete persisted records.
        var query = NewsArticles.AsNoTracking().Where(x => !SampleNewsIds.Contains(x.Id));
        if (publishedOnly) query = query.Where(x => x.Status == "published");
        return await query.OrderByDescending(x => x.UpdatedAtUtc).Select(x => ToView(x)).ToListAsync(cancellationToken);
    }

    public async Task<AdminNewsArticleView> SaveNewsAsync(SaveAdminNewsRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var id = Required(request.Id, 120, nameof(request.Id));
        var item = await NewsArticles.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        var before = item is null ? null : JsonSerializer.Serialize(ToView(item));
        if (item is null)
        {
            item = new AdminNewsArticle { Id = id };
            NewsArticles.Add(item);
        }

        item.Title = Required(request.Title, 300, nameof(request.Title));
        item.Summary = Required(request.Summary, 4000, nameof(request.Summary));
        // Omitted body preserves existing content for older clients; explicit empty clears it.
        if (request.Body is not null)
        {
            var body = request.Body.Trim();
            if (body.Length > 40000) throw new ArgumentException("News body exceeds 40000 characters.");
            item.Body = body.Length == 0 ? null : body;
        }
        item.Status = request.Status is "published" or "draft" ? request.Status : throw new ArgumentException("News status must be 'published' or 'draft'.");
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        var view = ToView(item);
        await AuditAsync("admin.content.news.save", "news", id, actorSubject, correlationId, ipAddress, before, JsonSerializer.Serialize(view), null, null, cancellationToken);
        return view;
    }

    public async Task<bool> DeleteNewsAsync(string id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await NewsArticles.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return false;
        var before = JsonSerializer.Serialize(ToView(item));
        NewsArticles.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.content.news.delete", "news", id, actorSubject, correlationId, ipAddress, before, null, null, null, cancellationToken);
        return true;
    }

    public async Task<AdminHeroVideoMetaView?> GetHeroMetaAsync(CancellationToken cancellationToken = default)
    {
        var item = await HeroVideos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        return item is null ? null : ToMeta(item);
    }

    public Task<AdminHeroVideo?> GetHeroAsync(CancellationToken cancellationToken = default) =>
        HeroVideos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);

    public async Task<AdminHeroVideoMetaView> SaveHeroAsync(string fileName, string contentType, byte[] data, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await HeroVideos.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        var before = item is null ? null : JsonSerializer.Serialize(ToMeta(item));
        if (item is null)
        {
            item = new AdminHeroVideo { Id = 1 };
            HeroVideos.Add(item);
        }

        item.FileName = Required(fileName, 240, nameof(fileName));
        item.ContentType = Required(contentType, 120, nameof(contentType));
        item.Size = data.LongLength;
        item.Data = data;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        var meta = ToMeta(item);
        await AuditAsync("admin.content.hero.save", "hero_video", "1", actorSubject, correlationId, ipAddress, before, JsonSerializer.Serialize(meta), null, null, cancellationToken);
        return meta;
    }

    public async Task<bool> DeleteHeroAsync(string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await HeroVideos.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (item is null) return false;
        var before = JsonSerializer.Serialize(ToMeta(item));
        HeroVideos.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.content.hero.delete", "hero_video", "1", actorSubject, correlationId, ipAddress, before, null, null, null, cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<AdminTrustedCompanyView>> ListTrustedCompaniesAsync(bool publishedOnly, CancellationToken cancellationToken = default)
    {
        var query = TrustedCompanies.AsNoTracking().AsQueryable();
        if (publishedOnly) query = query.Where(x => x.IsPublished);
        return await query.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => ToTrustedCompanyView(x)).ToListAsync(cancellationToken);
    }

    public async Task<AdminTrustedCompanyView> SaveTrustedCompanyAsync(int? id, SaveAdminTrustedCompanyRequest request, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = id is null ? null : await TrustedCompanies.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (id is not null && item is null) throw new KeyNotFoundException("Trusted company was not found.");
        var before = item is null ? null : JsonSerializer.Serialize(ToTrustedCompanyView(item));
        if (item is null)
        {
            item = new AdminTrustedCompany();
            TrustedCompanies.Add(item);
        }
        item.Name = Required(request.Name, 200, nameof(request.Name));
        item.SortOrder = Math.Clamp(request.SortOrder, 0, 10000);
        item.IsPublished = request.IsPublished;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        var view = ToTrustedCompanyView(item);
        await AuditAsync("admin.content.trusted-company.save", "trusted_company", item.Id.ToString(), actorSubject, correlationId, ipAddress, before, JsonSerializer.Serialize(view), null, null, cancellationToken);
        return view;
    }

    public async Task<bool> DeleteTrustedCompanyAsync(int id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await TrustedCompanies.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return false;
        var before = JsonSerializer.Serialize(ToTrustedCompanyView(item));
        TrustedCompanies.Remove(item);
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.content.trusted-company.delete", "trusted_company", id.ToString(), actorSubject, correlationId, ipAddress, before, null, null, null, cancellationToken);
        return true;
    }

    public async Task<AdminTrustedCompanyLogoMeta> SaveTrustedCompanyLogoAsync(int id, string fileName, string contentType, byte[] data, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await TrustedCompanies.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Trusted company was not found.");
        var before = item.LogoFileName is null ? null : JsonSerializer.Serialize(ToTrustedCompanyLogoMeta(item));
        item.LogoFileName = Required(fileName, 240, nameof(fileName));
        item.LogoContentType = Required(contentType, 120, nameof(contentType));
        item.LogoSize = data.LongLength;
        item.LogoData = data;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        var meta = ToTrustedCompanyLogoMeta(item);
        await AuditAsync("admin.content.trusted-company.logo.save", "trusted_company", id.ToString(), actorSubject, correlationId, ipAddress, before, JsonSerializer.Serialize(meta), null, null, cancellationToken);
        return meta;
    }

    public async Task<AdminTrustedCompanyLogo?> GetTrustedCompanyLogoAsync(int id, bool publishedOnly, CancellationToken cancellationToken = default)
    {
        var item = await TrustedCompanies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (!publishedOnly || x.IsPublished), cancellationToken);
        return item?.LogoData is null || item.LogoContentType is null || item.LogoFileName is null
            ? null
            : new AdminTrustedCompanyLogo(item.LogoFileName, item.LogoContentType, item.LogoSize ?? item.LogoData.LongLength, item.LogoData);
    }

    public async Task<bool> DeleteTrustedCompanyLogoAsync(int id, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var item = await TrustedCompanies.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item?.LogoData is null) return false;
        var before = JsonSerializer.Serialize(ToTrustedCompanyLogoMeta(item));
        item.LogoFileName = null;
        item.LogoContentType = null;
        item.LogoSize = null;
        item.LogoData = null;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.content.trusted-company.logo.delete", "trusted_company", id.ToString(), actorSubject, correlationId, ipAddress, before, null, null, null, cancellationToken);
        return true;
    }

    private Task AuditAsync(string action, string subjectType, string subjectId, string actor, string correlationId, string? ip, string? before, string? after, string? organizationId, string? projectId, CancellationToken cancellationToken) =>
        auditWriter.AppendAsync(new AuditWriteRequest(actor, action, subjectType, subjectId, correlationId, organizationId, projectId, before, after, ip), cancellationToken);

    private static string Required(string? value, int maxLength, string field)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length == 0) throw new ArgumentException($"{field} is required.");
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }

    private static string Limit(string? value, int maxLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }

    private static AdminOrganizationProfileView ToView(AdminOrganizationProfile x) => new(x.OrganizationId, x.Name, x.Manager, x.Mobile, x.ActivityArea, x.UpdatedAtUtc);
    private static AdminManagedProjectView ToView(AdminManagedProject x) => new(x.Id, x.Name, x.Province, x.Track, x.FundingPercent, x.FundingTarget, x.Status, x.Stage, x.UpdatedAtUtc);
    private static AdminNewsArticleView ToView(AdminNewsArticle x) => new(x.Id, x.Title, x.Summary, x.Status, x.UpdatedAtUtc, x.Body);
    private static AdminHeroVideoMetaView ToMeta(AdminHeroVideo x) => new(x.FileName, x.ContentType, x.Size, x.UpdatedAtUtc);
    private static AdminTrustedCompanyView ToTrustedCompanyView(AdminTrustedCompany x) => new(x.Id, x.Name, x.SortOrder, x.IsPublished, x.LogoData is not null, x.UpdatedAtUtc);
    private static AdminTrustedCompanyLogoMeta ToTrustedCompanyLogoMeta(AdminTrustedCompany x) => new(x.Id, x.LogoFileName ?? string.Empty, x.LogoContentType ?? "", x.LogoSize ?? 0, x.UpdatedAtUtc);
}
