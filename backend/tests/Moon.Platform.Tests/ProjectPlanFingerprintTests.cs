using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectPlanFingerprintTests
{
    [Fact]
    public void StageEvidenceIsVersionedAlignedAndBoundToExactPlan()
    {
        var id=Guid.NewGuid();
        var project=Guid.NewGuid();
        var steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new(){["عنوان پروژه"]=["Project"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new(){["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["A","B"],["تاریخ شروع"]=["1","2"],
                ["تاریخ پایان"]=["1","3"],["خروجی قابل تحویل فاز"]=["A output","B output"],
                ["شاخص فاز"]=["A KPI","B KPI"],["هدف و واحد شاخص فاز"]=["1 unit","2 units"],
                ["روش سنجش فاز"]=["A method","B method"],["بودجه فاز (تومان)"]=["40","60"],
                ["پرداخت فاز (تومان)"]=["40","60"],["زمان و شرایط پرداخت فاز"]=["A terms","B terms"]},
            ["3"]=new(){["بودجه کل پروژه (تومان)"]=["100"],["شرایط پیش‌پرداخت پروژه"]=["None"]},
            ["4"]=new(){["نوع مستندات"]=["General evidence"]}
        };
        ProjectVersion V(int schema,string? proposalJson=null)=>new(){Id=id,ProjectId=project,VersionNumber=1,Title="Project",
            FundingTargetMinor=1000,FundingTargetCurrency="IRR",
            ProposalDataJson=proposalJson??System.Text.Json.JsonSerializer.Serialize(new {planSchemaVersion=schema,steps})};
        var legacy=CompleteProjectPlan.BuildReview(V(1));
        Assert.True(legacy.StructurallyComplete);
        Assert.NotNull(CompleteProjectPlan.ValidateForSubmission(V(1)));
        Assert.Null(CompleteProjectPlan.Validate(V(1)));
        Assert.False(legacy.StageEvidenceRequirementsComplete);
        Assert.All(legacy.Stages!,x=>Assert.Null(x.RequiredEvidence));
        Assert.False(CompleteProjectPlan.BuildReview(V(2)).StructurallyComplete);
        Assert.NotNull(CompleteProjectPlan.ValidateForSubmission(V(2)));
        steps["2"][CompleteProjectPlan.StageEvidenceField]=["A proof"];
        Assert.False(CompleteProjectPlan.BuildReview(V(2)).StructurallyComplete);
        steps["2"][CompleteProjectPlan.StageEvidenceField]=["A proof"," "];
        Assert.False(CompleteProjectPlan.BuildReview(V(2)).StructurallyComplete);
        steps["2"][CompleteProjectPlan.StageEvidenceField]=["A proof","B proof"];
        var review=CompleteProjectPlan.BuildReview(V(2));
        Assert.True(review.StructurallyComplete);
        Assert.True(review.StageEvidenceRequirementsComplete);
        Assert.Null(CompleteProjectPlan.ValidateForSubmission(V(2)));
        Assert.NotNull(CompleteProjectPlan.ValidateForSubmission(V(1)));
        Assert.Equal("A proof",review.Stages![0].RequiredEvidence);
        Assert.Equal("B proof",review.Stages![1].RequiredEvidence);
        Assert.Equal("B proof",review.Sections[1].Rows[1].Fields.Last().Value);
        Assert.False(CompleteProjectPlan.BuildReview(V(1)).StageEvidenceRequirementsComplete);
        steps["2"][CompleteProjectPlan.StageEvidenceField]=["B proof","A proof"];
        Assert.NotEqual(review.PlanDigest,CompleteProjectPlan.BuildReview(V(2)).PlanDigest);
        var ambiguous=V(2,V(2).ProposalDataJson!.Replace("\"planSchemaVersion\":2","\"planSchemaVersion\":1,\"planSchemaVersion\":2"));
        Assert.False(CompleteProjectPlan.BuildReview(ambiguous).StructurallyComplete);
        Assert.NotNull(CompleteProjectPlan.ValidateForSubmission(ambiguous));
    }

    [Fact]
    public void FingerprintBindsExactContentIdentityAndArrayOrder()
    {
        var project=Guid.NewGuid();var id=Guid.NewGuid();
        ProjectVersion V(string json, long amount=1000, Guid? versionId=null)=>new()
        {
            Id=versionId??id,ProjectId=project,VersionNumber=1,Title="Project",Description="Plan",
            ProposalDataJson=json,FundingTargetMinor=amount,FundingTargetCurrency="IRR"
        };
        var expected=ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}"));
        Assert.Equal(expected,ProjectPlanFingerprint.Compute(V("{ \"b\":{\"y\":null,\"x\":true}, \"a\":[1,2]}")));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[2,1],\"b\":{\"x\":true,\"y\":null}}")));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}",1001)));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}",versionId:Guid.NewGuid())));
    }
}
