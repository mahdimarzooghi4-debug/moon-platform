using System.Text.Json;
using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ReportNotificationNoticeTests
{
    [Fact]
    public void ObligationsBindExactReportAndContributorWithoutContactOrDeliveryClaim()
    {
        var identity=new ReportIdentity(Guid.NewGuid(),Guid.NewGuid(),new string('a',64),1);
        var value=new ReportSmsObligation(Guid.NewGuid(),identity,Guid.NewGuid(),new string('b',64),
            Guid.NewGuid(),"COMPANY",Guid.NewGuid());
        var now=DateTimeOffset.UtcNow;
        var request=ReportNotificationNotice.Create(value,now);
        Assert.Equal(request,ReportNotificationNotice.Create(value,now));
        Assert.Equal(ReportNotificationNotice.EventType,request.EventType);
        Assert.Equal(value.PublicationAuditId.ToString("D"),request.CorrelationId);
        Assert.Equal(value,JsonSerializer.Deserialize<ReportSmsObligation>(request.PayloadJson));
        Assert.NotEqual(request.DeduplicationKey,ReportNotificationNotice.Create(value with {ContributorKind="INDIVIDUAL"},now).DeduplicationKey);
        Assert.NotEqual(request.DeduplicationKey,ReportNotificationNotice.Create(value with {ContributorRef=Guid.NewGuid()},now).DeduplicationKey);
        Assert.NotEqual(request.DeduplicationKey,ReportNotificationNotice.Create(value with {ReportId=Guid.NewGuid()},now).DeduplicationKey);
        Assert.NotEqual(request.DeduplicationKey,ReportNotificationNotice.Create(value with {Identity=identity with {ProjectId=Guid.NewGuid()}},now).DeduplicationKey);
        Assert.Equal($"/projects/{identity.ProjectId:D}#report-{value.ReportId:D}",ReportNotificationNotice.RelativeLink(identity.ProjectId,value.ReportId));
        Assert.Throws<ArgumentException>(()=>ReportNotificationNotice.Create(value with {ContributorRef=Guid.Empty},now));
        Assert.Throws<ArgumentException>(()=>ReportNotificationNotice.Create(value with {ContributorKind="UNKNOWN"},now));
        Assert.Throws<ArgumentException>(()=>ReportNotificationNotice.Create(value with {FundingClosureAuditId=Guid.Empty},now));
        Assert.Throws<ArgumentException>(()=>ReportNotificationNotice.Create(value with {PublicationAuditId=Guid.Empty},now));
        Assert.Throws<ArgumentException>(()=>ReportNotificationNotice.Create(value with {PublicDigest="unverified"},now));
    }
}
