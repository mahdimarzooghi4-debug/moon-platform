using System.Text.Json;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectSubmissionEvidenceTests
{
    [Fact]
    public void EvidenceMustMatchExactProjectOrganizationVersionAndDigest()
    {
        var project = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var version = Guid.NewGuid();
        var digest = new string('a',64);
        var plan = new SubmittedPlanReview(version,2,true,null,[],digest);
        string Payload(Guid id, int number, string? hash, bool locked = true) =>
            JsonSerializer.Serialize(new {VersionId=id, CurrentVersionNumber=number, PlanDigest=hash,
                IsLocked=locked, Status=ProjectStatuses.Submitted});
        var audit = new AuditEvent {Action="project.submitted",SubjectType="project",
            SubjectId=project.ToString(),ProjectId=project.ToString(),OrganizationId=owner.ToString(),
            ActorSubject="fixture",CorrelationId="fixture",AfterJson=Payload(version,2,digest)};
        string? Check() => ProjectSubmissionEvidence.Blocker([audit],project,owner,plan);
        Assert.Null(Check());
        Assert.Equal("submission_audit_missing",ProjectSubmissionEvidence.Blocker([],project,owner,plan));
        Assert.Equal("submission_audit_ambiguous",ProjectSubmissionEvidence.Blocker([audit,audit],project,owner,plan));
        foreach (var invalid in new[] {Payload(Guid.NewGuid(),2,digest),Payload(version,1,digest),
            Payload(version,2,new string('b',64)),Payload(version,2,digest,false),"{", "[]",
            Payload(version,2,digest).TrimEnd('}')+",\"PlanDigest\":\""+digest+"\"}"})
        {
            audit.AfterJson=invalid;
            Assert.Equal("submission_audit_mismatch",Check());
        }
        audit.AfterJson=Payload(version,2,null);
        Assert.Equal("submission_audit_missing",Check());
        audit.AfterJson=Payload(version,2,digest);
        audit.OrganizationId=Guid.NewGuid().ToString();
        Assert.Equal("submission_audit_mismatch",Check());
    }
}
