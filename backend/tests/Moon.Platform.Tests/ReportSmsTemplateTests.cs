using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ReportSmsTemplateTests
{
    [Fact]
    public void ApprovedTemplateUsesExactProjectNameAndReportLink()
    {
        var identity=new ReportIdentity(Guid.NewGuid(),Guid.NewGuid(),new string('a',64),1);
        var value=new ReportSmsObligation(Guid.NewGuid(),identity,Guid.NewGuid(),new string('b',64),Guid.NewGuid(),"COMPANY",Guid.NewGuid());
        var tokens=ReportSmsTemplate.Tokens("https://moon.example.invalid","نام پروژه",value);
        Assert.NotNull(tokens);
        Assert.Equal("811872",ReportSmsTemplate.Id);
        Assert.Equal(2,tokens!.Count);
        Assert.Equal("نام پروژه",tokens["PROJECT"]);
        Assert.Equal($"https://moon.example.invalid/projects/{identity.ProjectId:D}#report-{value.ReportId:D}",tokens["LINK"]);
        Assert.Equal(tokens["LINK"],ReportSmsTemplate.Tokens("https://moon.example.invalid/","نام پروژه",value with {Identity=identity with {StageSequence=null}})!["LINK"]);
        Assert.Null(ReportSmsTemplate.Tokens(null,"نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("http://moon.example.invalid","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://moon.example.invalid/private","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://user@moon.example.invalid","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://moon.example.invalid","",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://moon.example.invalid","نام پروژه",value with {ReportId=Guid.Empty}));
    }
}
