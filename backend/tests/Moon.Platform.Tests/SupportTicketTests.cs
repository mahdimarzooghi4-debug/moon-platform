using Microsoft.AspNetCore.Http;
using Moon.Platform.Api.Common.Auditing;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Support;
using Xunit;
namespace Moon.Platform.Tests;
public sealed class SupportTicketTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext CreateDb() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db = CreateDb();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db = CreateDb();await TestPostgresDatabase.DeleteAsync(db);}
    [Fact]
    public async Task Verified_request_projection_has_unique_receipt_and_concurrent_updates_fail_closed()
    {
        var input = new SubmitSupportRequest(Guid.NewGuid(), "Contact", "09123456789", null, "company", "contact", "Title", "Message", null);
        Assert.True(SupportValidation.TryCreate(input, out var ticket));
        Assert.True(SupportValidation.SameSubmission(ticket, ticket));
        Assert.True(SupportValidation.TryCreate(input with { Title = "Changed" }, out var altered));
        Assert.False(SupportValidation.SameSubmission(ticket, altered));
        Assert.False(SupportValidation.TryCreate(input with { Mobile = "123" }, out _));
        Assert.False(SupportValidation.ValidUpdate(new UpdateSupportRequest(1, "closed", "", false)));
        Assert.False(SupportEndpoints.MayManage(null));
        await using var db = CreateDb();db.Set<SupportTicket>().Add(ticket);await db.SaveChangesAsync();
        await using var another = CreateDb();var stale = await another.Set<SupportTicket>().SingleAsync(x => x.Id == ticket.Id);
        ticket.Status = "in_review";ticket.Revision++;await db.SaveChangesAsync();
        stale.Status = "closed";stale.ResponseNote = "Done";stale.Revision++;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => another.SaveChangesAsync());
    }

    [Fact]
    public async Task Footer_save_reuses_authorization_transaction_and_persists_all_social_urls()
    {
        await using var db = CreateDb();
        var original=await db.PublicFooterContactSettings.AsNoTracking().SingleAsync(x=>x.Id==1);
        var request=new UpdatePublicFooterContactSettings(original.Revision,original.Phone,original.Email,original.Address,
            "https://www.instagram.com/fixture","https://www.linkedin.com/company/fixture",
            "https://t.me/fixture","https://ble.ir/fixture");
        var context=new DefaultHttpContext();
        await using(var tx=await db.Database.BeginTransactionAsync())
        {
            var result=await SupportEndpoints.SaveFooterContactAsync(request,"fixture-admin",db,new AuditWriter(db),context,default);
            Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
            await tx.CommitAsync();
        }
        await using var read=CreateDb();
        var saved=await read.PublicFooterContactSettings.AsNoTracking().SingleAsync(x=>x.Id==1);
        Assert.Equal(original.Revision+1,saved.Revision);
        Assert.Equal(request.InstagramUrl,saved.InstagramUrl);
        Assert.Equal(request.LinkedInUrl,saved.LinkedInUrl);
        Assert.Equal(request.TelegramUrl,saved.TelegramUrl);
        Assert.Equal(request.BaleUrl,saved.BaleUrl);
        Assert.Single(await read.AuditEvents.Where(x=>x.Action=="public_footer_contact.updated" && x.ActorSubject=="fixture-admin").ToListAsync());
        await using(var tx=await read.Database.BeginTransactionAsync())
        {
            var stale=await SupportEndpoints.SaveFooterContactAsync(request,"fixture-admin",read,new AuditWriter(read),context,default);
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
            var invalid=await SupportEndpoints.SaveFooterContactAsync(request with { Revision=saved.Revision,InstagramUrl="javascript:alert(1)" },
                "fixture-admin",read,new AuditWriter(read),context,default);
            Assert.Equal(400,Assert.IsAssignableFrom<IStatusCodeHttpResult>(invalid).StatusCode);
            await tx.CommitAsync();
        }
        await using var verify=CreateDb();
        Assert.Equal(saved.Revision,(await verify.PublicFooterContactSettings.AsNoTracking().SingleAsync(x=>x.Id==1)).Revision);
        Assert.Single(await verify.AuditEvents.Where(x=>x.Action=="public_footer_contact.updated" && x.ActorSubject=="fixture-admin").ToListAsync());
    }
}
