using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ReportSmsTemplateTests
{
    [Fact]
    public void ApprovedTemplateUsesFixedDomainAndShortPublicationPath()
    {
        var identity=new ReportIdentity(Guid.NewGuid(),Guid.NewGuid(),new string('a',64),1);
        var value=new ReportSmsObligation(Guid.NewGuid(),identity,Guid.NewGuid(),new string('b',64),Guid.NewGuid(),"COMPANY",Guid.NewGuid());
        var tokens=ReportSmsTemplate.Tokens("https://mahcsr.ir","نام پروژه",value);
        Assert.NotNull(tokens);
        Assert.Equal("811872",ReportSmsTemplate.Id);
        Assert.Equal(2,tokens!.Count);
        Assert.Equal("نام پروژه",tokens["PROJECT"]);
        Assert.Equal($"r/{value.PublicationAuditId:N}",tokens["LINK"]);
        Assert.Equal(34,tokens["LINK"].Length);
        Assert.Equal(tokens["LINK"],ReportSmsTemplate.Tokens("https://mahcsr.ir/","نام پروژه",value with {Identity=identity with {StageSequence=null}})!["LINK"]);
        Assert.NotEqual(tokens["LINK"],ReportSmsTemplate.Tokens("https://mahcsr.ir","نام پروژه",value with {PublicationAuditId=Guid.NewGuid()})!["LINK"]);
        Assert.Null(ReportSmsTemplate.Tokens(null,"نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("http://mahcsr.ir","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://mahcsr.ir/private","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://user@mahcsr.ir","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://other.example.invalid","نام پروژه",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://mahcsr.ir","",value));
        Assert.Null(ReportSmsTemplate.Tokens("https://mahcsr.ir","نام پروژه",value with {ReportId=Guid.Empty}));
        Assert.Null(ReportSmsTemplate.Tokens("https://mahcsr.ir","نام پروژه",value with {PublicationAuditId=Guid.Empty}));
        var longTitle=new string('ا',39)+"😀 ادامه";
        var shortened=ReportSmsTemplate.Tokens("https://mahcsr.ir",longTitle,value)!["PROJECT"];
        Assert.Equal(new string('ا',39)+"…",shortened);
        Assert.Equal(40,shortened.Length);
        Assert.Equal(new string('ا',40),ReportSmsTemplate.Tokens("https://mahcsr.ir",new string('ا',40),value)!["PROJECT"]);
    }
}
