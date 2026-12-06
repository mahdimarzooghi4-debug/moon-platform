using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class RecordedReportCommandTests : IAsyncLifetime
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"moon-intake-"+Guid.NewGuid().ToString("N"));
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);if(Directory.Exists(root))Directory.Delete(root,true);}
    private sealed class FixtureAdmission(VerifiedReportProof? proof):IRecordedReportAdmission
    {
        public Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller,RecordReportCommand command,MoonDbContext db,CancellationToken ct)=>Task.FromResult(proof);
    }

    public enum FundingScenario { Legacy, Full, Shortfall, Stopped, StoppedWithDelegation, NoReceipts }

    [Theory]
    [InlineData(FundingScenario.Legacy)]
    [InlineData(FundingScenario.Full)]
    [InlineData(FundingScenario.Shortfall)]
    [InlineData(FundingScenario.Stopped)]
    [InlineData(FundingScenario.StoppedWithDelegation)]
    [InlineData(FundingScenario.NoReceipts)]
    public async Task ReportReviewAndPublicationRespectVerifiedFundingHistory(FundingScenario scenario)
    {
        var verifiedFunding = scenario != FundingScenario.Legacy;
        var shortfall = scenario == FundingScenario.Shortfall;
        var stopped = scenario is FundingScenario.Stopped or FundingScenario.StoppedWithDelegation;
        var delegated = scenario == FundingScenario.StoppedWithDelegation;
        await using var db=Db();
        var owner=new Organization{Name="Startup fixture",Type="startup"};
        var house=new Organization{Name="Aineh fixture",Type="creative_house"};
        var author=new AppUser{ExternalSubject="fixture-startup"};
        var reviewer=new AppUser{ExternalSubject="fixture-reviewer"};
        db.Organizations.AddRange(owner,house);db.Users.AddRange(author,reviewer);
        db.Memberships.Add(new Membership{UserId=reviewer.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        db.Memberships.Add(new Membership{UserId=author.Id,OrganizationId=owner.Id,RoleId=SystemRoles.StartupId});
        var project=new Project{OrganizationId=owner.Id,CreatedBySubject=author.ExternalSubject,Status=ProjectStatuses.Published,
            SubmittedAtUtc=DateTimeOffset.UtcNow,ApprovedAtUtc=DateTimeOffset.UtcNow,PublishedAtUtc=DateTimeOffset.UtcNow.AddDays(-2),PublishedBySubject=verifiedFunding
                ? ApprovedProjectPublication.SystemActor : reviewer.ExternalSubject};
        db.Projects.Add(project);
        static string PlanJson(string budgetToman, string advance = "ندارد") => JsonSerializer.Serialize(new {planSchemaVersion=2,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new(){["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new(){["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["Stage"],["تاریخ شروع"]=["1"],
                ["تاریخ پایان"]=["30"],["خروجی قابل تحویل فاز"]=["Output"],["شاخص فاز"]=["KPI"],
                ["هدف و واحد شاخص فاز"]=["1 unit"],["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=[budgetToman],
                ["پرداخت فاز (تومان)"]=[budgetToman],["زمان و شرایط پرداخت فاز"]=["Terms"],
                [CompleteProjectPlan.StageEvidenceField]=["Evidence for KPI"]},
            ["3"]=new(){["بودجه کل پروژه (تومان)"]=[budgetToman],["شرایط پیش‌پرداخت پروژه"]=[advance]}
        }});
        var version=new ProjectVersion{ProjectId=project.Id,VersionNumber=1,Title="Fixture",CreatedBySubject=author.ExternalSubject,
            ProposalDataJson=PlanJson(shortfall ? "30000" : "20000", verifiedFunding && !shortfall && !stopped ? "5000 تومان پس از مجوز خانه خلاق" : "ندارد"),FundingTargetMinor=shortfall ? 300_000 : 200_000,FundingTargetCurrency="IRR",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);await db.SaveChangesAsync();await db.Entry(version).ReloadAsync();
        var digest=ProjectPlanFingerprint.Compute(version);
        var identity=new ReportIdentity(project.Id,version.Id,digest,1);
        var closure = verifiedFunding ? await RecordVerifiedFundingAsync(db, project, version, reviewer, scenario) : null;
        if (scenario == FundingScenario.NoReceipts)
        {
            Assert.NotNull(closure);
            var zeroClosure = Assert.IsType<DirectFundingClosureRecord>(closure.Closure);
            Assert.Equal(DirectFundingClosure.Zero, zeroClosure.Outcome);
            Assert.Equal(0L, zeroClosure.ReceivedRial);
            Assert.Empty(await db.DirectFundingReceipts.ToListAsync());
            await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, reviewer);
            var start = new ProjectStartAuthorizationCommand(project.Id, version.Id, digest,
                zeroClosure.AssociationId, new DateOnly(2028, 1, 1), Guid.NewGuid());
            Assert.Equal("start_evidence_not_verified", (await new ProjectStartAuthorizationCommands(db, new RecordedFundingStartAdmission())
                .ExecuteAsync(FinanceCaller(reviewer, SystemRoles.ProductOwner), start)).Code);
            return;
        }
        if (stopped)
        {
            Assert.NotNull(closure);
            await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, reviewer);
            await VerifyStoppedResidualReturnAsync(db, project, version, reviewer, closure, budget => PlanJson(budget), delegated,
                new LocalReportArtifactStore(root));
            return;
        }
        if (shortfall)
        {
            Assert.NotNull(closure);
            Assert.Equal(DirectFundingClosure.Shortfall, closure.Closure?.Outcome);
            Assert.Equal(200_000L, closure.Closure?.ReceivedRial);
            Assert.Equal(300_000L, closure.Closure?.TargetRial);
            await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, reviewer);
            var closureIdForRedesign = Assert.IsType<Guid>(closure.AuditId);
            var startup = FinanceCaller(author, SystemRoles.Startup);
            var aineh = FinanceCaller(reviewer, SystemRoles.ProductOwner);
            var redesign = new ShortfallRedesignCommands(db);
            var originalStart = new ProjectStartAuthorizationCommand(project.Id, version.Id, digest,
                closure.Closure!.AssociationId, new DateOnly(2028, 1, 1), Guid.NewGuid());
            var authorize = new ProjectStartAuthorizationCommands(db, new RecordedFundingStartAdmission());
            Assert.Equal("start_evidence_not_verified", (await authorize.ExecuteAsync(aineh, originalStart)).Code);

            var submitPlan = new SubmitShortfallPlan(project.Id, closureIdForRedesign, 0, Guid.NewGuid(),
                "Fixture revised scope", "Reduced scope", PlanJson("20000"));
            Assert.Equal("redesign_plan_incomplete_or_budget_mismatch",
                (await redesign.SubmitAsync(startup, submitPlan with { ProposalJson = PlanJson("30000") })).Code);
            var submitted = await redesign.SubmitAsync(startup, submitPlan);
            Assert.Equal("applied", submitted.Code);
            var revised = Assert.IsType<ShortfallPlanEvent>(submitted.Last);
            Assert.Equal(200_000L, revised.BudgetRial);
            Assert.NotEqual(version.Id, revised.VersionId);

            var start = originalStart with { ExpectedVersionId = revised.VersionId, ExpectedPlanDigest = revised.PlanDigest };
            Assert.Equal("start_evidence_not_verified", (await authorize.ExecuteAsync(aineh, start)).Code);
            var review = new ReviewShortfallPlan(project.Id, closureIdForRedesign, revised.VersionId, revised.PlanDigest,
                submitted.Revision, Guid.NewGuid(), true, null);
            Assert.Equal("aineh_authority_required", (await redesign.ReviewAsync(startup, review)).Code);
            var approved = await redesign.ReviewAsync(aineh, review);
            Assert.Equal("applied", approved.Code);
            Assert.Equal(ShortfallRedesignCommands.Approved, approved.Last?.Kind);
            Assert.Equal("start_evidence_not_verified", (await authorize.ExecuteAsync(aineh, originalStart)).Code);
            Assert.False(await db.AuditEvents.AnyAsync(row => row.Action == "execution.start.authorized"));

            var authorized = await authorize.ExecuteAsync(aineh, start);
            Assert.Equal("applied", authorized.Code);
            var authorization = await db.AuditEvents.AsNoTracking().SingleAsync(row =>
                row.Action == "execution.start.authorized" && row.Id == authorized.AuthorizationAuditId);
            using var details = JsonDocument.Parse(authorization.AfterJson!);
            Assert.Equal(revised.VersionId, details.RootElement.GetProperty("VersionId").GetGuid());
            Assert.Equal(closureIdForRedesign, details.RootElement.GetProperty("FundingClosureAuditId").GetGuid());
            Assert.Equal(approved.AuditId, details.RootElement.GetProperty("RedesignApprovalAuditId").GetGuid());
            Assert.Equal(200_000L, details.RootElement.GetProperty("ApprovedBudgetRial").GetInt64());
            Assert.Equal(version.VersionNumber, (await db.Projects.AsNoTracking().SingleAsync()).CurrentVersionNumber);
            return;
        }
        FixtureExecutionPaymentAdmission? paymentAdmission = null;
        if (closure?.Closure is { } funding)
        {
            await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, reviewer);
            var aineh = FinanceCaller(reviewer, SystemRoles.ProductOwner);
            var start = await new ProjectStartAuthorizationCommands(db, new RecordedFundingStartAdmission())
                .ExecuteAsync(aineh, new(project.Id, version.Id, digest, funding.AssociationId,
                    new DateOnly(2028, 1, 1), Guid.NewGuid()));
            Assert.Equal("applied", start.Code);
            paymentAdmission = await FixtureExecutionPaymentAdmission.BeginAsync(db, aineh, owner.Id,
                new(project.Id, version.Id, digest, funding.AssociationId, funding.OrganizationId,
                    Assert.IsType<Guid>(start.AuthorizationAuditId)));
        }
        else
        {
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(reviewer.ExternalSubject, "execution.start.authorized", "project",
                project.Id.ToString(), "fixture-start", OrganizationId:owner.Id.ToString(), ProjectId:project.Id.ToString(),
                AfterJson:JsonSerializer.Serialize(new { VersionId = version.Id, PlanDigest = digest })));
        }
        var bytes=System.Text.Encoding.UTF8.GetBytes("actual test report draft");
        var store=new LocalReportArtifactStore(root);
        var actualAdmission=new StoredReportDraftAdmission(store);
        var attachment=System.Text.Encoding.UTF8.GetBytes("actual supporting evidence");
        var attachmentDigest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(attachment));
        var submit=new RecordReportCommand(identity,"SUBMITTED",Guid.NewGuid(),
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),0,Guid.NewGuid(),
            StageEvidence:new("Observed test result",false,[attachmentDigest]));
        // Real private draft intake: no recorded report or publication is created.
        {
            var intake=new StartupReportArtifactIntake(db,store);
            ClaimsPrincipal Caller(AppUser u)=>new(new ClaimsIdentity(
                [new Claim("sub",u.ExternalSubject),new Claim("roles",SystemRoles.Startup)],"fixture"));
            Assert.Equal("report_authority_required",(await intake.StoreAsync(Caller(reviewer),identity,submit.ReportId,bytes)).Code);
            Assert.Equal("approved_plan_changed",(await intake.StoreAsync(Caller(author),identity with {PlanDigest=new string('f',64)},submit.ReportId,bytes)).Code);
            Assert.Equal("approved_plan_changed",(await intake.StoreAsync(Caller(author),identity with {StageSequence=2},submit.ReportId,bytes)).Code);
            Assert.False(Directory.Exists(root));
            var stored=await intake.StoreAsync(Caller(author),identity,submit.ReportId,bytes);
            Assert.Equal("stored_draft",stored.Code);
            Assert.NotNull(stored.Artifact);
            Assert.Equal(bytes,await store.ReadVerifiedAsync(stored.Artifact!));
            Assert.Equal(stored,(await intake.StoreAsync(Caller(author),identity,submit.ReportId,bytes)));
            var evidenceStored=await intake.StoreAsync(Caller(author),identity,submit.ReportId,attachment,kind:ReportArtifactKind.StageEvidence);
            Assert.Equal("stored_draft",evidenceStored.Code);
            Assert.Equal(attachmentDigest,evidenceStored.Artifact!.Digest);
            var earlyFinalEvidence=await intake.StoreAsync(Caller(author),identity with {StageSequence=null},submit.ReportId,
                attachment,kind:ReportArtifactKind.FinalReportEvidence);
            Assert.Equal("all_approved_stages_must_be_complete",earlyFinalEvidence.Code);
            // A real storage adapter enables staging independently of report admission.
            var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IReportArtifactStore>(services,store);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,new ReportArtifactIntakeOptions(1024));
            await using var provider=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext {RequestServices=provider};
            var viewResult=await ProjectLifecyclePanelEndpoints.ReadStartupAsync(project.Id,Caller(author),context,db,default);
            var view=Assert.IsType<ProjectLifecycleView>(((Microsoft.AspNetCore.Http.IValueHttpResult)viewResult).Value);
            Assert.Equal(version.Id,view.ReportVersionId);
            Assert.Equal(digest,view.ReportPlanDigest);
            Assert.All(view.Reports,row=>{Assert.True(row.CanUploadArtifact);Assert.False(row.CanSubmit);});
            Assert.Equal(2,view.Reports.Count);
            Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.report.recorded"||a.Action=="execution.report.publication_requested"));
        }
        var authorProof=new VerifiedReportProof(author.ExternalSubject,"fixture-only-report",null,null,null);
        var performance=new StagePerformanceFacts(true,true,true,true,true,false,true);
        var reviewProof=new VerifiedReportProof(reviewer.ExternalSubject,"fixture-only-review",new string('b',64),performance,null);
        async Task<RecordedReportResult> Run(RecordReportCommand c,AppUser u,string role,VerifiedReportProof? proof)
        {
            await using var writer=Db();
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",u.ExternalSubject),new Claim("roles",role)],"fixture"));
            return await new RecordedReportCommands(writer,new FixtureAdmission(proof)).ExecuteAsync(caller,c);
        }
        Assert.Equal("report_authority_required",(await Run(submit,author,"fixture-startup-role",authorProof)).Code);
        Assert.Equal("report_authority_required",(await Run(submit,reviewer,SystemRoles.Startup,
            authorProof with {ActorSubject=reviewer.ExternalSubject})).Code);
        Assert.Equal("report_evidence_not_verified",(await Run(submit,author,SystemRoles.Startup,null)).Code);
        await using var reportServices = new ServiceCollection()
            .AddSingleton<IRecordedReportAdmission>(actualAdmission).BuildServiceProvider();
        async Task<RecordedReportResult> RunActual(RecordReportCommand command, AppUser user, string role)
        {
            await using var writer = Db();
            var caller = FinanceCaller(user, role);
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = reportServices };
            var id = command.Identity;
            var response = command.Kind == ApprovedReportingBoundary.Submitted
                ? await ProjectLifecyclePanelEndpoints.SubmitReportAsync(id.ProjectId, new(id.ApprovedVersionId, id.PlanDigest,
                    id.StageSequence, command.ReportId, command.ReportDigest, command.ExpectedRevision, command.CommandId,
                    command.StageEvidence, command.FinalReportEvidence), caller, context, writer, default)
                : await ProjectLifecyclePanelEndpoints.ReviewReportAsync(id.ProjectId, new(id.ApprovedVersionId, id.PlanDigest,
                    id.StageSequence, command.ReportId, command.ReportDigest, command.ExpectedRevision, command.CommandId,
                    command.Kind == ApprovedReportingBoundary.Approved, command.RejectionReason, command.StageApproval,
                    command.FinalApproval), caller, context, writer, default);
            Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
            var value = Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(response).Value;
            var code = JsonSerializer.SerializeToElement(value).GetProperty("Code").GetString();
            return new(code!);
        }
        Assert.Equal("report_evidence_not_verified",(await RunActual(submit with {ReportDigest=new string('f',64)},author,SystemRoles.Startup)).Code);
        Assert.Equal("report_evidence_not_verified",(await RunActual(submit with {StageEvidence=null},author,SystemRoles.Startup)).Code);
        Assert.Equal("report_evidence_not_verified",(await RunActual(submit with {StageEvidence=new("Observed",false,[new string('f',64)])},author,SystemRoles.Startup)).Code);
        Assert.Equal("applied",(await RunActual(submit,author,SystemRoles.Startup)).Code);
        var submittedAudit=await db.AuditEvents.AsNoTracking().SingleAsync(a=>a.Action=="execution.report.recorded");
        var submittedEvent=JsonSerializer.Deserialize<ApprovedReportEvent>(submittedAudit.AfterJson!)!;
        Assert.StartsWith(StageEvidenceManifest.ReferencePrefix,submittedEvent.EvidenceRef);
        var manifestDigest=submittedEvent.EvidenceRef[StageEvidenceManifest.ReferencePrefix.Length..];
        var manifest=JsonSerializer.Deserialize<StageEvidenceManifest>(await store.ReadVerifiedAsync(
            new(identity,submit.ReportId,ReportArtifactKind.StageEvidenceManifest,manifestDigest)))!;
        Assert.Equal("Evidence for KPI",manifest.RequiredEvidence);
        Assert.Equal(attachmentDigest,Assert.Single(manifest.AttachmentDigests));
        Assert.True(actualAdmission.SupportsApproval(1));
        Assert.True(actualAdmission.SupportsApproval(null));
        var rejection=submit with {Kind="REJECTED",ExpectedRevision=1,CommandId=Guid.NewGuid(),RejectionReason="Missing evidence",StageEvidence=null};
        var unauthorizedReviewer = closure is null ? reviewer : author;
        Assert.Equal("report_authority_required", (await Run(rejection, unauthorizedReviewer, SystemRoles.ProductOwner, reviewProof)).Code);
        if (closure is null)
            await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,reviewer);
        {
            var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IReportArtifactStore>(services,store);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IRecordedReportAdmission>(services,actualAdmission);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,new ReportArtifactIntakeOptions(1024));
            await using var provider=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext {RequestServices=provider};
            var reviewerCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
                new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
            var findings=new RecordStageFindings(version.Id,digest,1,submit.ReportDigest,1,manifestDigest,Guid.NewGuid(),
                true,true,false,"Evidence examined","Deliverable examined","KPI target not established");
            async Task<Microsoft.AspNetCore.Http.IResult> Findings(RecordStageFindings input,ClaimsPrincipal actor)
            {
                await using var writer=Db();
                return await ProjectLifecyclePanelEndpoints.RecordStageFindingsAsync(project.Id,submit.ReportId,input,actor,context,writer,default);
            }
            var startupCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",author.ExternalSubject),
                new Claim("roles",SystemRoles.Startup)],"fixture"));
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Findings(findings,startupCaller));
            Assert.Equal(400,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(findings with {KpisAchieved=null},reviewerCaller)).StatusCode);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(findings with {ExpectedRevision=2},reviewerCaller)).StatusCode);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(findings with {ManifestDigest=new string('f',64)},reviewerCaller)).StatusCode);
            var findingReceipt=Assert.IsType<StageFindingsReceipt>(((Microsoft.AspNetCore.Http.IValueHttpResult)await Findings(findings,reviewerCaller)).Value);
            Assert.Equal(submittedEvent.EventId,findingReceipt.SubmissionEventId);
            Assert.Equal(manifestDigest,findingReceipt.ManifestDigest);
            Assert.False(findingReceipt.KpisAchieved);
            Assert.Equal(findingReceipt,((Microsoft.AspNetCore.Http.IValueHttpResult)await Findings(findings,reviewerCaller)).Value);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(findings with {KpisAchieved=true},reviewerCaller)).StatusCode);
            Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction));
            Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.report.recorded"));
            Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.report.publication_requested"));
            var input=new PrepareReportPublicDraft(version.Id,digest,1,submit.ReportDigest,1,Guid.NewGuid(),"Public draft fixture");
            async Task<Microsoft.AspNetCore.Http.IResult> Prepare(PrepareReportPublicDraft draft,ClaimsPrincipal actor)
            {
                await using var writer=Db();
                return await ProjectLifecyclePanelEndpoints.PreparePublicDraftAsync(project.Id,submit.ReportId,draft,actor,context,writer,default);
            }
            var denied=await Prepare(input,new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",author.ExternalSubject),
                new Claim("roles",SystemRoles.Startup)],"fixture")));
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(denied);
            var stale=await Prepare(input with {ExpectedRevision=2},reviewerCaller);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)stale).StatusCode);
            var result=await Prepare(input,reviewerCaller);
            var receipt=Assert.IsType<PreparedReportPublicDraft>(((Microsoft.AspNetCore.Http.IValueHttpResult)result).Value);
            Assert.Equal(submit.ReportDigest,receipt.ReportDigest);
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(input.Text),await store.ReadVerifiedAsync(
                new(identity,submit.ReportId,ReportArtifactKind.PublicRepresentation,receipt.PublicDigest)));
            Assert.Equal(receipt,((Microsoft.AspNetCore.Http.IValueHttpResult)await Prepare(input,reviewerCaller)).Value);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Prepare(input with {Text="different"},reviewerCaller)).StatusCode);
            Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.report.public_draft_prepared"));
            Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.report.publication_requested"));
            var negativeApproval=rejection with {Kind="APPROVED",RejectionReason=null,CommandId=Guid.NewGuid(),
                StageApproval=new(findings.CommandId,input.CommandId,receipt.PublicDigest,true,true)};
            Assert.Equal("report_evidence_not_verified",(await RunActual(negativeApproval,reviewer,SystemRoles.ProductOwner)).Code);
        }
        Assert.Equal("report_evidence_not_verified",(await RunActual(rejection with {Kind="APPROVED",RejectionReason=null},reviewer,SystemRoles.ProductOwner)).Code);
        Assert.Equal("applied",(await RunActual(rejection,reviewer,SystemRoles.ProductOwner)).Code);
        // Even a trusted fixture claiming every stage is complete cannot
        // close the project when the actual stage is rejected.
        var final=submit with {Identity=identity with {StageSequence=null},ReportId=Guid.NewGuid(),
            ReportDigest=new string('d',64),CommandId=Guid.NewGuid(),StageEvidence=null};
        Assert.Equal("applied",(await Run(final,author,SystemRoles.Startup,authorProof)).Code);
        var finalApproval=final with {Kind="APPROVED",ExpectedRevision=1,CommandId=Guid.NewGuid()};
        var finalProof=new VerifiedReportProof(reviewer.ExternalSubject,"fixture-only-final",new string('e',64),null,
            new FinalReportFacts([1],[1],true,true,true,true,true,true,true,true,true,true,false));
        Assert.Equal("all_approved_stages_must_be_complete",(await Run(finalApproval,reviewer,SystemRoles.ProductOwner,finalProof)).Code);
        Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.operational_closed"));
        Assert.Equal("applied",(await Run(final with {Kind="REJECTED",ExpectedRevision=1,CommandId=Guid.NewGuid(),RejectionReason="Fixture premature report"},
            reviewer,SystemRoles.ProductOwner,reviewProof)).Code);
        var correctedBytes=System.Text.Encoding.UTF8.GetBytes("corrected test report and evidence");
        var correction=submit with {ReportId=Guid.NewGuid(),ReportDigest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(correctedBytes)),
            ExpectedRevision=2,CommandId=Guid.NewGuid(),StageEvidence=new("Corrected observed result",true,[])};
        var authorCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",author.ExternalSubject),new Claim("roles",SystemRoles.Startup)],"fixture"));
        Assert.Equal("stored_draft",(await new StartupReportArtifactIntake(db,store).StoreAsync(authorCaller,identity,correction.ReportId,correctedBytes)).Code);
        Assert.Equal("applied",(await RunActual(correction,author,SystemRoles.Startup)).Code);
        var approval=correction with {Kind="APPROVED",ExpectedRevision=3,CommandId=Guid.NewGuid(),StageEvidence=null};
        Assert.Equal("complete_performance_not_established",(await Run(approval,reviewer,SystemRoles.ProductOwner,
            reviewProof with {StagePerformance=performance with {AllObligationsFulfilled=false}})).Code);
        {
            var correctedRow=await db.AuditEvents.AsNoTracking().Where(a=>a.Action=="execution.report.recorded"
                && a.SubjectId==project.Id.ToString()+":1").ToListAsync();
            var correctedEvent=correctedRow.Select(a=>JsonSerializer.Deserialize<ApprovedReportEvent>(a.AfterJson!)!).Single(e=>e.Revision==3);
            var correctedManifest=correctedEvent.EvidenceRef[StageEvidenceManifest.ReferencePrefix.Length..];
            var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IReportArtifactStore>(services,store);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IRecordedReportAdmission>(services,actualAdmission);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,new ReportArtifactIntakeOptions(1024));
            await using var provider=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext {RequestServices=provider};
            var reviewerCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
                new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
            var finding=new RecordStageFindings(version.Id,digest,1,correction.ReportDigest,3,correctedManifest,Guid.NewGuid(),
                true,true,true,"Evidence examined","Deliverable verified","KPI verified");
            await using(var writer=Db())
                Assert.IsType<StageFindingsReceipt>(((Microsoft.AspNetCore.Http.IValueHttpResult)await ProjectLifecyclePanelEndpoints.RecordStageFindingsAsync(
                    project.Id,correction.ReportId,finding,reviewerCaller,context,writer,default)).Value);
            var draft=new PrepareReportPublicDraft(version.Id,digest,1,correction.ReportDigest,3,Guid.NewGuid(),"Reviewed public text");
            PreparedReportPublicDraft publicReceipt;
            await using(var writer=Db())
                publicReceipt=Assert.IsType<PreparedReportPublicDraft>(((Microsoft.AspNetCore.Http.IValueHttpResult)await ProjectLifecyclePanelEndpoints.PreparePublicDraftAsync(
                    project.Id,correction.ReportId,draft,reviewerCaller,context,writer,default)).Value);
            var selection=new StageApprovalSelection(finding.CommandId,draft.CommandId,publicReceipt.PublicDigest,true,true);
            Assert.Equal("report_evidence_not_verified",(await RunActual(approval with {StageApproval=selection with {PrivacyReviewed=false}},reviewer,SystemRoles.ProductOwner)).Code);
            Assert.Equal("report_evidence_not_verified",(await RunActual(approval with {StageApproval=selection with {PublicDigest=new string('f',64)}},reviewer,SystemRoles.ProductOwner)).Code);
            approval=approval with {StageApproval=selection};
        }
        var results=await Task.WhenAll(RunActual(approval,reviewer,SystemRoles.ProductOwner),
            RunActual(approval with {CommandId=Guid.NewGuid()},reviewer,SystemRoles.ProductOwner));
        Assert.Single(results,x=>x.Code=="applied");
        Assert.Single(results,x=>x.Code=="report_revision_changed");
        if (paymentAdmission is not null)
        {
            var receiver = closure!.Closure!.OrganizationId;
            var receiverAccount = await db.Users.AsNoTracking().SingleAsync(x => x.ExternalSubject == "fixture-receipt-verifier");
            var recipientCaller = FinanceCaller(receiverAccount, SystemRoles.Supervisor);
            var houseCaller = FinanceCaller(reviewer, SystemRoles.ProductOwner);
            async Task<Microsoft.AspNetCore.Http.IResult> Register(Guid reportId, ClaimsPrincipal caller)
            {
                await using var writer = Db();
                await using var provider = new ServiceCollection()
                    .AddSingleton(new ApprovedReportPublication(writer, store)).BuildServiceProvider();
                var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = provider };
                return await AinehStageReleaseRequests.RegisterAsync(project.Id, reportId, caller, context, writer, default);
            }
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Register(approval.ReportId, recipientCaller));
            Assert.Equal(409, ((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Register(submit.ReportId, houseCaller)).StatusCode);

            await using var readDb = Db();
            await using var readProvider = new ServiceCollection()
                .AddSingleton(new ApprovedReportPublication(readDb, store)).BuildServiceProvider();
            var readContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = readProvider };
            async Task<OrganizationPanelReleaseRequest> ReadRequest()
            {
                var response = await OrganizationPanelEndpoints.ListReleaseRequestsAsync(
                    receiver, recipientCaller, readContext, readDb, default);
                return Assert.Single(Assert.IsAssignableFrom<IEnumerable<OrganizationPanelReleaseRequest>>(
                    Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(response).Value));
            }
            Assert.Null((await ReadRequest()).RequestedAtUtc);
            var paymentCount = await db.AuditEvents.CountAsync(x => x.Action == DirectExecutionPayments.PaymentAction);
            var releases = await Task.WhenAll(Register(approval.ReportId, houseCaller), Register(approval.ReportId, houseCaller));
            Assert.All(releases, result => Assert.Equal(200,
                ((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)result).StatusCode));
            var recorded = await db.AuditEvents.AsNoTracking().SingleAsync(x => x.Action == "execution.stage_release.requested");
            var visible = await ReadRequest();
            Assert.Equal(recorded.OccurredAtUtc, visible.RequestedAtUtc);
            Assert.Equal(approval.ReportId, visible.ReportId);
            Assert.Equal(paymentCount, await db.AuditEvents.CountAsync(x => x.Action == DirectExecutionPayments.PaymentAction));
            await paymentAdmission.VerifyStagePaymentAsync(db, approval.ReportId);
            await paymentAdmission.AssertSettlementBlockedBeforeCompletionAsync(db);
        }
        var finalIdentity=identity with {StageSequence=null};
        var finalBytes=System.Text.Encoding.UTF8.GetBytes("actual comprehensive final report");
        final=final with {ReportId=Guid.NewGuid(),ReportDigest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(finalBytes)),
            ExpectedRevision=2,CommandId=Guid.NewGuid()};
        Assert.Equal("stored_draft",(await new StartupReportArtifactIntake(db,store).StoreAsync(authorCaller,finalIdentity,final.ReportId,finalBytes)).Code);
        var finalAttachment=System.Text.Encoding.UTF8.GetBytes("final report supporting evidence");
        var finalAttachmentDigest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(finalAttachment));
        var finalAttachmentStored=await new StartupReportArtifactIntake(db,store).StoreAsync(authorCaller,finalIdentity,final.ReportId,
            finalAttachment,kind:ReportArtifactKind.FinalReportEvidence);
        Assert.Equal("stored_draft",finalAttachmentStored.Code);
        var finalEvidenceInput=new FinalReportEvidenceSubmission("Reviewed outcomes","Reviewed KPIs","Reviewed social effects",
            "Compared with approved plan","Operational summary","Financial summary","Evidence summary",false,[finalAttachmentDigest]);
        var finalCommand=final with {FinalReportEvidence=finalEvidenceInput};
        Assert.Equal("report_evidence_not_verified",(await RunActual(finalCommand with {FinalReportEvidence=null},author,SystemRoles.Startup)).Code);
        Assert.Equal("applied",(await RunActual(finalCommand,author,SystemRoles.Startup)).Code);
        var finalRows=await db.AuditEvents.AsNoTracking().Where(a=>a.Action=="execution.report.recorded"&&a.SubjectId==project.Id.ToString()+":final").ToListAsync();
        var finalEvent=finalRows.Select(a=>JsonSerializer.Deserialize<ApprovedReportEvent>(a.AfterJson!)!).Single(e=>e.Revision==3);
        var finalManifestDigest=finalEvent.EvidenceRef[FinalReportEvidenceManifest.ReferencePrefix.Length..];
        var finalManifest=JsonSerializer.Deserialize<FinalReportEvidenceManifest>(await store.ReadVerifiedAsync(
            new(finalIdentity,final.ReportId,ReportArtifactKind.FinalReportEvidenceManifest,finalManifestDigest)))!;
        Assert.Equal(new[]{1},finalManifest.ApprovedStages.Select(x=>x.StageSequence));
        Assert.Equal(finalAttachmentDigest,Assert.Single(finalManifest.AttachmentDigests));
        finalApproval=final with {Kind="APPROVED",ExpectedRevision=3,CommandId=Guid.NewGuid()};
        Assert.Equal("report_evidence_not_verified",(await RunActual(finalApproval,reviewer,SystemRoles.ProductOwner)).Code);
        {
            var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IReportArtifactStore>(services,store);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IRecordedReportAdmission>(services,actualAdmission);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,new ReportArtifactIntakeOptions(1024));
            await using var provider=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
            var context=new Microsoft.AspNetCore.Http.DefaultHttpContext {RequestServices=provider};
            var reviewerCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
                new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
            var yes=new FinalReviewFinding(true,"Fixture reviewed evidence");
            var finding=new RecordFinalFindings(version.Id,digest,final.ReportDigest,3,finalManifestDigest,Guid.NewGuid(),
                new(yes,yes,yes,yes,yes,yes,yes));
            async Task<Microsoft.AspNetCore.Http.IResult> Findings(RecordFinalFindings input,ClaimsPrincipal actor)
            {
                await using var writer=Db();
                return await ProjectLifecyclePanelEndpoints.RecordFinalFindingsAsync(project.Id,final.ReportId,input,actor,context,writer,default);
            }
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Findings(finding,authorCaller));
            Assert.Equal(400,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(finding with {Findings=finding.Findings with {Evidence=new(null,"Unknown")}},reviewerCaller)).StatusCode);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(finding with {ExpectedRevision=2},reviewerCaller)).StatusCode);
            var negative=finding with {CommandId=Guid.NewGuid(),Findings=finding.Findings with {Evidence=new(false,"Evidence insufficient")}};
            Assert.IsType<FinalFindingsReceipt>(((Microsoft.AspNetCore.Http.IValueHttpResult)await Findings(negative,reviewerCaller)).Value);
            var draft=new PrepareReportPublicDraft(version.Id,digest,null,final.ReportDigest,3,Guid.NewGuid(),"Reviewed final public text");
            PreparedReportPublicDraft publicReceipt;
            await using(var writer=Db())
                publicReceipt=Assert.IsType<PreparedReportPublicDraft>(((Microsoft.AspNetCore.Http.IValueHttpResult)await ProjectLifecyclePanelEndpoints.PreparePublicDraftAsync(
                    project.Id,final.ReportId,draft,reviewerCaller,context,writer,default)).Value);
            var negativeSelection=new FinalApprovalSelection(negative.CommandId,draft.CommandId,publicReceipt.PublicDigest,true,true);
            Assert.Equal("report_evidence_not_verified",(await RunActual(finalApproval with {FinalApproval=negativeSelection},reviewer,SystemRoles.ProductOwner)).Code);
            var receipt=Assert.IsType<FinalFindingsReceipt>(((Microsoft.AspNetCore.Http.IValueHttpResult)await Findings(finding,reviewerCaller)).Value);
            Assert.Equal(finalEvent.EventId,receipt.SubmissionEventId);
            Assert.Equal(receipt,((Microsoft.AspNetCore.Http.IValueHttpResult)await Findings(finding,reviewerCaller)).Value);
            Assert.Equal(409,((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)await Findings(finding with {Findings=finding.Findings with {Evidence=new(false,"Different")}},reviewerCaller)).StatusCode);
            var selection=new FinalApprovalSelection(finding.CommandId,draft.CommandId,publicReceipt.PublicDigest,true,true);
            Assert.Equal("report_evidence_not_verified",(await RunActual(finalApproval with {FinalApproval=selection with {PrivacyReviewed=false}},reviewer,SystemRoles.ProductOwner)).Code);
            Assert.Equal("report_evidence_not_verified",(await RunActual(finalApproval with {FinalApproval=selection with {PublicDigest=new string('f',64)}},reviewer,SystemRoles.ProductOwner)).Code);
            Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.operational_closed"));
            finalApproval=finalApproval with {FinalApproval=selection};
        }
        Assert.Equal("applied",(await RunActual(finalApproval,reviewer,SystemRoles.ProductOwner)).Code);
        Assert.Equal(8,await db.AuditEvents.CountAsync(a=>a.Action=="execution.report.recorded"));
        Assert.Equal(2,await db.AuditEvents.CountAsync(a=>a.Action=="execution.report.publication_requested"));
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.operational_closed"));
        Assert.False(await db.AuditEvents.AnyAsync(a=>a.Action=="execution.report.published"));
        Assert.Null(await Moon.Platform.Api.Modules.Funding.IndividualReceiptContact.ResolveAsync(db,project.Id,Guid.NewGuid()));
        await using(var contactRead=await db.Database.BeginTransactionAsync())
        {
            Assert.Null(await Moon.Platform.Api.Modules.Funding.IndividualReceiptContact.ResolveAsync(db,project.Id,Guid.NewGuid()));
            await contactRead.CommitAsync();
        }
        var publisher=new ApprovedReportPublication(db,store);
        Assert.Empty((await publisher.ReadPublicAsync(project.Id))!);
        Assert.Null(await publisher.ReadPublicAsync(Guid.NewGuid()));
        Assert.Equal("publication_request_missing",(await publisher.PublishAsync(Guid.NewGuid())).Code);
        var requests=await db.AuditEvents.AsNoTracking().Where(a=>a.Action==ApprovedReportPublication.RequestedAction).ToListAsync();
        var stageRequest=requests.Single(a=>a.SubjectId==project.Id.ToString()+":1");
        var finalRequest=requests.Single(a=>a.SubjectId==project.Id.ToString()+":final");
        var notifications=new ReportNotificationPreparation(db,publisher);
        Assert.Equal("publication_not_verified",(await notifications.PrepareAsync(stageRequest.Id)).Code);
        Assert.Null(await publisher.ReadLinkedReportAsync(stageRequest.Id));
        Assert.Null(await publisher.ReadLinkedReportAsync(Guid.NewGuid()));
        Assert.False(await db.OutboxMessages.AnyAsync(x=>x.EventType==ReportNotificationNotice.EventType));
        var missingStore=new LocalReportArtifactStore(Path.Combine(root,"missing-public"));
        Assert.Equal("publication_evidence_unavailable",(await new ApprovedReportPublication(db,missingStore).PublishAsync(stageRequest.Id)).Code);
        Assert.Empty((await publisher.ReadPublicAsync(project.Id))!);
        async Task<ReportPublicationResult> Publish(Guid request)
        {
            await using var writer=Db();
            return await new ApprovedReportPublication(writer,store).PublishAsync(request);
        }
        var publications=await Task.WhenAll(Publish(stageRequest.Id),Publish(stageRequest.Id));
        Assert.Single(publications,p=>p.Code=="published");
        Assert.Single(publications,p=>p.Code=="already_published");
        var stagePublic=Assert.Single((await publisher.ReadPublicAsync(project.Id))!);
        Assert.Equal(1,stagePublic.Stage);
        Assert.Equal(correction.ReportId,stagePublic.ReportId);
        Assert.Equal("Reviewed public text",stagePublic.Text);
        await using (var publicationServices = new ServiceCollection()
            .AddDbContext<MoonDbContext>(options => options.UseNpgsql(_testConnection))
            .AddSingleton<IReportArtifactStore>(store)
            .AddScoped<ApprovedReportPublication>()
            .BuildServiceProvider())
        {
            var publicationWorker = new ApprovedReportPublicationWorker(
                publicationServices.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ApprovedReportPublicationWorker>.Instance);
            await publicationWorker.DispatchPendingAsync(default);
        }
        Assert.Equal("already_published",(await Publish(finalRequest.Id)).Code);
        var publicReports=(await publisher.ReadPublicAsync(project.Id))!;
        Assert.Equal(2,publicReports.Count);
        Assert.Null(publicReports[1].Stage);
        Assert.Equal(final.ReportId,publicReports[1].ReportId);
        Assert.Equal("Reviewed final public text",publicReports[1].Text);
        Assert.DoesNotContain("actual comprehensive final report",JsonSerializer.Serialize(publicReports));
        Assert.DoesNotContain("fixture-reviewer",JsonSerializer.Serialize(publicReports));
        Assert.DoesNotContain(finalManifestDigest,JsonSerializer.Serialize(publicReports));
        Assert.Equal(10,await db.AuditEvents.CountAsync(a=>a.Action=="execution.report.recorded"));
        Assert.Equal(2,await db.AuditEvents.CountAsync(a=>a.Action==ApprovedReportPublication.CompletedAction));
        var publicationRows=await db.AuditEvents.AsNoTracking().Where(a=>a.Action==ApprovedReportPublication.CompletedAction).ToListAsync();
        foreach(var publishedRow in publicationRows)
        {
            if (!verifiedFunding)
                Assert.Equal("contributor_history_unverified",(await notifications.PrepareAsync(publishedRow.Id)).Code);
            var linked=await publisher.ReadLinkedReportAsync(publishedRow.Id);
            Assert.NotNull(linked);
            Assert.Equal(project.Id,linked!.ProjectId);
            Assert.Equal("Fixture",linked.ProjectTitle);
            Assert.Equal(publicReports.Single(x=>x.ReportId==linked.Report.ReportId),linked.Report);
            Assert.DoesNotContain("fixture-reviewer",JsonSerializer.Serialize(linked));
            Assert.DoesNotContain(finalManifestDigest,JsonSerializer.Serialize(linked));
        }
        Assert.Null(await publisher.ReadLinkedReportAsync(finalRequest.Id));
        Assert.False(await db.OutboxMessages.AnyAsync(x=>x.EventType==ReportNotificationNotice.EventType));
        Assert.False(await db.AuditEvents.AnyAsync(x=>x.Action==ReportNotificationPreparation.PreparedAction));
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.operational_closed"));
        Assert.Empty(await db.FundingPayments.ToListAsync());
        Assert.Empty(await db.Set<ExecutionDisbursement>().ToListAsync());
        Assert.Empty(await db.Set<ExecutionImpactReport>().ToListAsync());
        if (verifiedFunding)
            await VerifySmsDispatchAsync(store, publicationRows, correction.ReportId, final.ReportId);
        if (paymentAdmission is not null)
            await paymentAdmission.VerifyFinancialSettlementAsync(db);
    }

    private static async Task VerifyStoppedResidualReturnAsync(MoonDbContext db, Project project, ProjectVersion version,
        AppUser reviewer, DirectFundingClosureResult closure, Func<string, string> planJson, bool delegated, IReportArtifactStore store)
    {
        var funding = Assert.IsType<DirectFundingClosureRecord>(closure.Closure);
        var authority = FinanceCaller(reviewer, SystemRoles.ProductOwner);
        var organizationUser = await db.Users.AsNoTracking().SingleAsync(row => row.ExternalSubject == "fixture-receipt-verifier");
        var organization = FinanceCaller(organizationUser, SystemRoles.Supervisor);
        const string publicNotice = "Fixture public stoppage notice";
        await using var noticeServices = new ServiceCollection()
            .AddSingleton(store)
            .AddSingleton(new ReportArtifactIntakeOptions(4096))
            .AddScoped<IProjectStoppageAdmission, StoredStoppageNoticeAdmission>()
            .BuildServiceProvider();
        await using var noticeScope = noticeServices.CreateAsyncScope();
        var noticeContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = noticeScope.ServiceProvider };
        var stopCommand = new StopProjectFromPanel(version.Id, funding.PlanDigest, funding.AssociationId,
            "Private fixture stoppage reason", Guid.NewGuid(), publicNotice);
        var rejected = await ProjectLifecyclePanelEndpoints.StopAsync(project.Id, stopCommand, authority, noticeContext, db, default);
        Assert.Equal(409, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(rejected).StatusCode);

        var stop = await ProjectLifecyclePanelEndpoints.StopAsync(project.Id, stopCommand with { PrivacyReviewed = true },
            authority, noticeContext, db, default);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(stop).StatusCode);
        var key = project.Id.ToString("D");
        var stopId = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key
            && row.Action == "execution.project.stopped").Select(row => row.Id).SingleAsync();
        var publisher = new StoppagePublication(db, store);
        var publicationRequest = await db.AuditEvents.AsNoTracking().SingleAsync(row =>
            row.Action == StoppagePublication.RequestedAction && row.ProjectId == key);
        Assert.Null(await publisher.ReadPublicAsync(project.Id));
        if (!delegated) await AssertPublicationAsync();

        async Task AssertPublicationAsync()
        {
            Assert.Equal("published", (await publisher.PublishAsync(publicationRequest.Id)).Code);
            Assert.Equal("already_published", (await publisher.PublishAsync(publicationRequest.Id)).Code);
            var published = Assert.IsType<PublishedStoppageNotice>(await publisher.ReadPublicAsync(project.Id));
            Assert.Equal(publicNotice, published.Text);
            Assert.Single(await db.AuditEvents.AsNoTracking().Where(row => row.Action == StoppagePublication.CompletedAction).ToListAsync());
        }

        var evidence = new FixtureResidualAdmission();
        var reconcile = new DirectStoppedResidual(db, evidence);
        var command = new ResidualReconciliationCommand(project.Id, funding.OrganizationId, stopId, Guid.NewGuid());
        Assert.Equal("residual_organization_authority_required", (await reconcile.RecordAsync(authority, command)).Code);
        Assert.Equal("residual_evidence_unverified", (await reconcile.RecordAsync(organization, command)).Code);
        evidence.ObligationsResolved = true;
        using var unconfigured = new ServiceCollection().BuildServiceProvider();
        await using var services = new ServiceCollection().AddSingleton<IStoppedResidualAdmission>(evidence).BuildServiceProvider();
        Microsoft.AspNetCore.Http.DefaultHttpContext Context(IServiceProvider provider) => new() { RequestServices = provider };
        async Task<OrganizationStoppedEntry> StoppedStatus(IServiceProvider provider)
        {
            var page = await OrganizationProjectActivityEndpoints.ListStoppedAsync(funding.OrganizationId, 1,
                organization, Context(provider), db, default);
            var result = Assert.IsType<OrganizationActivityPage<OrganizationStoppedEntry>>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(page).Value);
            return Assert.Single(result.Items, item => item.ProjectId == project.Id);
        }

        Assert.False((await StoppedStatus(unconfigured)).CanReconcile);
        Assert.True((await StoppedStatus(services)).CanReconcile);
        async Task<Microsoft.AspNetCore.Http.IResult> ReconcilePanel(IServiceProvider provider) =>
            await OrganizationProjectActivityEndpoints.ReconcileStoppedAsync(funding.OrganizationId, project.Id,
                new(command.CommandId), organization, Context(provider), db, default);
        Assert.Equal(503, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
            await ReconcilePanel(unconfigured)).StatusCode);

        var response = await ReconcilePanel(services);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(response).StatusCode);
        var panelRow = await StoppedStatus(services);
        Assert.Equal("reconciled", panelRow.ReconciliationStatus);
        Assert.False(panelRow.CanReconcile);
        Assert.Equal(2, panelRow.ShareCount);
        var residual = await reconcile.RecordAsync(organization, command);
        Assert.Equal("already_reconciled", residual.Code);
        var reconciliationId = Assert.IsType<Guid>(residual.AuditId);
        var record = Assert.IsType<RecordedResidualReconciliation>(residual.Record);
        Assert.Equal(200_000L, record.ReceivedRial);
        Assert.Equal(80_000L, record.DistributableRial);
        Assert.Equal(2, record.Shares.Count);
        Assert.All(record.Shares, share => Assert.Equal(40_000L, share.WholeRial));
        Assert.Equal(reconciliationId, (await reconcile.RecordAsync(organization, command)).AuditId);

        if (delegated) await AssertPublicationAsync();
        Assert.False(await db.OutboxMessages.AnyAsync(row => row.EventType == "StoppedProjectChoiceSmsRequested"));

        var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleAsync(row =>
            row.ProjectId == project.Id && row.TransactionFingerprint == new string('a', 64));
        var contributorRef = $"INDIVIDUAL:{receipt.ContributorRef:D}";
        var contributor = organization;
        await using var choiceServices = new ServiceCollection()
            .AddSingleton<IResidualChoiceAdmission>(new RecordedResidualChoiceAdmission(db, publisher)).BuildServiceProvider();
        var choiceContext = Context(choiceServices);
        var view = await ResidualChoiceEndpoint.ViewAsync(project.Id, contributor, choiceContext, default);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(view).StatusCode);
        var repeatedView = await ResidualChoiceEndpoint.ViewAsync(project.Id, contributor, choiceContext, default);
        Assert.Equal(Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(view).Value,
            Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(repeatedView).Value);
        Assert.Single(await db.AuditEvents.AsNoTracking().Where(row => row.Action == "funding.residual.notice_viewed").ToListAsync());
        var choiceInput = new SubmitResidualChoice(Guid.NewGuid(), ResidualInstructionKinds.Return, null);
        async Task<Microsoft.AspNetCore.Http.IResult> SubmitChoice(IServiceProvider provider, SubmitResidualChoice input) =>
            await ResidualChoiceEndpoint.RecordAsync(project.Id, input,
                contributor, Context(provider), db, default);
        Assert.Equal(503, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
            await SubmitChoice(unconfigured, choiceInput)).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
            await SubmitChoice(choiceServices, choiceInput with { DestinationProjectId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
            await SubmitChoice(choiceServices, choiceInput)).StatusCode);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
            await SubmitChoice(choiceServices, choiceInput)).StatusCode);
        var instruction = await db.AuditEvents.AsNoTracking().SingleAsync(row => row.Action == DirectResidualChoices.Action
            && row.CorrelationId == choiceInput.CommandId.ToString("D"));
        Assert.False(await db.AuditEvents.AnyAsync(row => row.Action == DirectResidualDisposition.ReturnAction));

        var returnEvidence = new FixtureResidualReturnAdmission(contributorRef, receipt);
        var disposition = new DirectResidualDisposition(db, returnEvidence, TimeProvider.System);
        var refund = new RecordResidualDispositionCommand(Guid.NewGuid(), project.Id, funding.OrganizationId,
            stopId, reconciliationId, instruction.Id, null, null, null, Guid.NewGuid());
        Assert.Equal("residual_disposition_evidence_unverified", (await disposition.RecordAsync(organization, refund)).Code);
        returnEvidence.Reconciled = true;
        var recorded = await RecordDispositionThroughPanelAsync(db, organization, refund, returnEvidence);
        Assert.Equal("recorded", recorded.Code);
        Assert.Equal(recorded.AuditId, (await disposition.RecordAsync(organization, refund)).AuditId);
        Assert.Equal("residual_disposition_already_recorded",
            (await disposition.RecordAsync(organization, refund with { CommandId = Guid.NewGuid() })).Code);
        var row = await db.AuditEvents.AsNoTracking().SingleAsync(item => item.Action == DirectResidualDisposition.ReturnAction);
        var returned = JsonSerializer.Deserialize<RecordedResidualDisposition>(row.AfterJson!)!;
        Assert.Equal(40_000L, returned.AmountRial);
        Assert.Equal(contributorRef, returned.Share.ContributorRef);

        var otherReceipt = await db.DirectFundingReceipts.AsNoTracking().SingleAsync(item =>
            item.ProjectId == project.Id && item.TransactionFingerprint == new string('b', 64));
        await VerifyStoppedResidualTransferAsync(db, project, reviewer, organization, stopId, reconciliationId,
            otherReceipt, planJson, delegated);
    }

    private static async Task VerifyStoppedResidualTransferAsync(MoonDbContext db, Project source, AppUser reviewer,
        ClaimsPrincipal organization, Guid stopId, Guid reconciliationId, DirectFundingReceipt sourceReceipt,
        Func<string, string> planJson, bool delegated)
    {
        async Task<(Project Project, ProjectVersion Version, ProjectReceivingOrganization Association)> Destination(long budget)
        {
            var destination = new Project
            {
                OrganizationId = source.OrganizationId,
                CreatedBySubject = source.CreatedBySubject,
                Status = ProjectStatuses.Published,
                SubmittedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-3),
                ApprovedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2),
                PublishedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
                PublishedBySubject = ApprovedProjectPublication.SystemActor
            };
            var version = new ProjectVersion
            {
                ProjectId = destination.Id, VersionNumber = 1, Title = "Fixture destination", CreatedBySubject = source.CreatedBySubject,
                ProposalDataJson = planJson((budget / 10).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                FundingTargetMinor = budget, FundingTargetCurrency = "IRR", IsLocked = true, LockedAtUtc = DateTimeOffset.UtcNow
            };
            db.Projects.Add(destination);
            db.ProjectVersions.Add(version);
            await db.SaveChangesAsync();
            await db.Entry(destination).ReloadAsync();
            await db.Entry(version).ReloadAsync();

            var association = new ProjectReceivingOrganization
            {
                ProjectId = destination.Id, RegisteredOrganizationId = sourceReceipt.OrganizationId,
                ReviewedVersionNumber = version.VersionNumber, SelectedBySubject = reviewer.ExternalSubject,
                CorrelationId = Guid.NewGuid().ToString("D"), SelectedAtUtc = destination.PublishedAtUtc!.Value
            };
            db.ProjectReceivingOrganizations.Add(association);
            await db.SaveChangesAsync();
            var key = destination.Id.ToString("D");
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(ApprovedProjectPublication.SystemActor,
                ApprovedProjectPublication.CompletedAction, "project", key, association.CorrelationId,
                OrganizationId: destination.OrganizationId.ToString("D"), ProjectId: key,
                AfterJson: JsonSerializer.Serialize(new
                {
                    destination.Status, VersionId = version.Id, PlanDigest = CompleteProjectPlan.BuildReview(version).PlanDigest,
                    association.AssociationId, destination.PublishedAtUtc
                })));
            return (destination, version, association);
        }

        var insufficient = await Destination(30_000);
        var destination = await Destination(40_000);
        var org = sourceReceipt.OrganizationId;
        var contributorRef = $"INDIVIDUAL:{sourceReceipt.ContributorRef:D}";
        var contributor = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "fixture-transfer-contributor")], "fixture"));
        var choices = new DirectResidualChoices(db, new FixtureResidualChoiceAdmission(contributorRef, true), TimeProvider.System);
        var transfer = new ResidualChoiceCommand(Guid.NewGuid(), source.Id, org, stopId, reconciliationId,
            ResidualInstructionKinds.Transfer, destination.Project.Id);
        Guid instructionId;
        Guid? selectionId = null;
        Guid holdId;
        if (delegated)
        {
            var aineh = FinanceCaller(reviewer, SystemRoles.ProductOwner);
            var selection = new DelegatedResidualSelectionCommand(Guid.NewGuid(), source.Id, org, stopId,
                reconciliationId, Guid.NewGuid(), destination.Project.Id);
            Assert.Equal("verified_delegation_required", (await choices.SelectDelegatedDestinationAsync(aineh, selection)).Code);
            var delegation = await choices.RecordAsync(contributor, transfer with
            {
                Kind = ResidualInstructionKinds.DelegateAineh,
                DestinationProjectId = null
            });
            Assert.Equal("recorded", delegation.Code);
            Assert.Null(delegation.ReservationAuditId);
            instructionId = Assert.IsType<Guid>(delegation.AuditId);
            selection = selection with { DelegationAuditId = instructionId };
            Assert.Equal("aineh_principal_required", (await choices.SelectDelegatedDestinationAsync(organization, selection)).Code);
            Assert.Equal("destination_capacity_not_verified", (await choices.SelectDelegatedDestinationAsync(aineh,
                selection with { DestinationProjectId = insufficient.Project.Id })).Code);
            await using var services = new ServiceCollection()
                .AddSingleton<IResidualChoiceAdmission>(new FixtureResidualChoiceAdmission(contributorRef, true))
                .BuildServiceProvider();
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            async Task<IReadOnlyList<AinehResidualDelegation>> ReadDelegations()
            {
                var result = await AinehResidualSelectionEndpoints.ListAsync(source.Id, aineh, context, db, default);
                return Assert.IsAssignableFrom<IReadOnlyList<AinehResidualDelegation>>(
                    Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);
            }
            Assert.Equal(instructionId, Assert.Single(await ReadDelegations()).DelegationAuditId);
            var panelResult = await AinehResidualSelectionEndpoints.SelectAsync(source.Id,
                new(selection.CommandId, instructionId, destination.Project.Id), aineh, context, db, default);
            var selected = Assert.IsType<ResidualChoiceResult>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(panelResult).Value);
            Assert.Equal("recorded", selected.Code);
            Assert.Empty(await ReadDelegations());
            selectionId = Assert.IsType<Guid>(selected.AuditId);
            holdId = Assert.IsType<Guid>(selected.ReservationAuditId);
            Assert.Equal(holdId, (await choices.SelectDelegatedDestinationAsync(aineh, selection)).ReservationAuditId);
            Assert.Equal("delegated_destination_already_selected", (await choices.SelectDelegatedDestinationAsync(aineh,
                selection with { CommandId = Guid.NewGuid() })).Code);
        }
        else
        {
            Assert.Equal("destination_capacity_not_verified", (await choices.RecordAsync(contributor,
                transfer with { DestinationProjectId = insufficient.Project.Id })).Code);
            var choice = await choices.RecordAsync(contributor, transfer);
            Assert.Equal("recorded", choice.Code);
            instructionId = Assert.IsType<Guid>(choice.AuditId);
            holdId = Assert.IsType<Guid>(choice.ReservationAuditId);
            Assert.Equal(holdId, (await choices.RecordAsync(contributor, transfer)).ReservationAuditId);
        }
        var closer = new DirectFundingClosure(db, new FixtureClosureAdmission());
        Assert.Equal("pending_payment_unresolved", (await closer.CloseAsync(destination.Project.Id)).Code);

        var proof = new VerifiedDirectReceipt(Guid.NewGuid(), destination.Project.Id, org, destination.Version.Id,
            destination.Association.AssociationId, sourceReceipt.AccountRef, sourceReceipt.AccountVerificationEventId,
            sourceReceipt.ContributorRef, sourceReceipt.ContributorKind, 40_000, DateTimeOffset.UtcNow, new string('f', 64),
            "fixture-destination-credit", "fixture-destination-reconciliation", organization.FindFirstValue("sub")!);
        var receipt = await new DirectFundingReceiptCommands(db, new FixtureTransferReceiptAdmission(proof)).RecordAsync(organization,
            new(destination.Project.Id, org, destination.Version.Id, destination.Association.AssociationId, proof.EvidenceId, Guid.NewGuid()));
        Assert.Equal("recorded", receipt.Code);
        Assert.Equal("pending_payment_unresolved", (await closer.CloseAsync(destination.Project.Id)).Code);

        var credit = await db.DirectFundingReceipts.AsNoTracking().SingleAsync(row => row.Id == receipt.ReceiptId);
        var evidence = new FixtureResidualTransferAdmission(contributorRef, credit);
        var disposition = new DirectResidualDisposition(db, evidence, TimeProvider.System);
        var record = new RecordResidualDispositionCommand(Guid.NewGuid(), source.Id, org, stopId, reconciliationId,
            instructionId, selectionId, holdId, destination.Project.Id, Guid.NewGuid());
        var transferred = await RecordDispositionThroughPanelAsync(db, organization, record, evidence);
        Assert.Equal("recorded", transferred.Code);
        Assert.Equal(transferred.AuditId, (await disposition.RecordAsync(organization, record)).AuditId);
        Assert.Equal(1, await db.AuditEvents.CountAsync(row => row.Action == DirectResidualDisposition.TransferReceiptAction));
        var closed = await closer.CloseAsync(destination.Project.Id);
        Assert.Equal("closed", closed.Code);
        Assert.Equal(40_000L, closed.Closure?.ReceivedRial);
    }

    private static async Task<ResidualDispositionResult> RecordDispositionThroughPanelAsync(MoonDbContext db,
        ClaimsPrincipal organization, RecordResidualDispositionCommand command, IResidualDispositionAdmission evidence)
    {
        await using var services = new ServiceCollection().AddSingleton<IResidualDispositionAdmission>(evidence).BuildServiceProvider();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
        async Task<OrganizationStoppedEntry> ReadProject()
        {
            var page = await OrganizationProjectActivityEndpoints.ListStoppedAsync(
                command.OrganizationId, 1, organization, context, db, default);
            var data = Assert.IsType<OrganizationActivityPage<OrganizationStoppedEntry>>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(page).Value);
            return Assert.Single(data.Items, row => row.ProjectId == command.SourceProjectId);
        }

        var before = await ReadProject();
        Assert.NotNull(before.DispositionOptions);
        var selected = Assert.Single(before.DispositionOptions, row => row.InstructionAuditId == command.InstructionAuditId);
        Assert.Equal(command.SelectionAuditId, selected.SelectionAuditId);
        Assert.Equal(command.ReservationAuditId, selected.ReservationAuditId);
        Assert.Equal(command.DestinationProjectId, selected.DestinationProjectId);
        var input = new OrganizationProjectActivityEndpoints.SubmitStoppedDisposition(command.CommandId, selected.StopAuditId,
            selected.ReconciliationAuditId, selected.InstructionAuditId, selected.SelectionAuditId, selected.ReservationAuditId,
            selected.DestinationProjectId, command.EvidenceId);
        var result = await OrganizationProjectActivityEndpoints.RecordStoppedDispositionAsync(
            command.OrganizationId, command.SourceProjectId, input, organization, context, db, default);
        Assert.Equal(200, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
        var after = await ReadProject();
        Assert.NotNull(after.DispositionOptions);
        Assert.DoesNotContain(after.DispositionOptions, row => row.InstructionAuditId == command.InstructionAuditId);
        return Assert.IsType<ResidualDispositionResult>(
            Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);
    }

    private sealed class FixtureTransferReceiptAdmission(VerifiedDirectReceipt proof) : IDirectReceiptAdmission
    {
        public Task<VerifiedDirectReceipt?> VerifyAsync(ClaimsPrincipal caller, RecordDirectReceiptCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedDirectReceipt?>(proof);
    }

    private sealed class FixtureResidualTransferAdmission(string contributorRef, DirectFundingReceipt credit)
        : IResidualDispositionAdmission
    {
        public Task<VerifiedResidualDisposition?> VerifyAsync(ClaimsPrincipal caller, RecordResidualDispositionCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedResidualDisposition?>(new(
                command, caller.FindFirstValue("sub")!, contributorRef, credit.AmountRial, credit.AccountRef,
                credit.AccountVerificationEventId, credit.ReceivedAtUtc, credit.TransactionFingerprint, credit.Id,
                "fixture-transfer-evidence", "fixture-transfer-reconciliation"));
    }

    private sealed class FixtureResidualAdmission : IStoppedResidualAdmission
    {
        public bool ObligationsResolved { get; set; }

        public Task<VerifiedResidualReconciliation?> VerifyAsync(ClaimsPrincipal caller, ResidualReconciliationCommand command,
            ResidualFinancialBaseline baseline, MoonDbContext db, CancellationToken ct) =>
            Task.FromResult<VerifiedResidualReconciliation?>(new(command.CommandId, command.ProjectId, command.OrganizationId,
                command.StopAuditId, baseline.HistoryDigest, baseline.ReceivedRial, 80_000, true, ObligationsResolved,
                caller.FindFirstValue("sub")!, "fixture-residual-reconciliation"));
    }

    private sealed class FixtureResidualChoiceAdmission(string contributorRef, bool destinationEligible = false) : IResidualChoiceAdmission
    {
        private readonly DateTimeOffset deadline = DateTimeOffset.UtcNow.AddDays(5);

        public Task<VerifiedResidualChoice?> VerifyAsync(ClaimsPrincipal caller, ResidualChoiceCommand command,
            CancellationToken ct) => Task.FromResult<VerifiedResidualChoice?>(new(
                command, caller.FindFirstValue("sub")!, contributorRef, "fixture-notification", deadline));

        public Task<bool> IsDestinationEligibleAsync(Guid projectId, MoonDbContext db, CancellationToken ct) =>
            Task.FromResult(destinationEligible);
    }

    private sealed class FixtureResidualReturnAdmission(string contributorRef, DirectFundingReceipt receipt)
        : IResidualDispositionAdmission
    {
        public bool Reconciled { get; set; }

        public Task<VerifiedResidualDisposition?> VerifyAsync(ClaimsPrincipal caller, RecordResidualDispositionCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedResidualDisposition?>(Reconciled
                ? new(command, caller.FindFirstValue("sub")!, contributorRef, 40_000, receipt.AccountRef,
                    receipt.AccountVerificationEventId, DateTimeOffset.UtcNow, new string('e', 64), null,
                    "fixture-bank-return", "fixture-return-reconciliation")
                : null);
    }

    private const string FixtureMobile = "09000000000";

    private async Task<DirectFundingClosureResult> RecordVerifiedFundingAsync(
        MoonDbContext db, Project project, ProjectVersion version, AppUser reviewer, FundingScenario scenario)
    {
        var stopped = scenario is FundingScenario.Stopped or FundingScenario.StoppedWithDelegation;
        await db.Entry(project).ReloadAsync();
        var recipient = new Organization { Name = "Receipt fixture", Type = "supervisor" };
        var verifier = new AppUser { ExternalSubject = "fixture-receipt-verifier" };
        var moonAdmin = new AppUser { ExternalSubject = "fixture-account-verifier" };
        var association = new ProjectReceivingOrganization
        {
            ProjectId = project.Id,
            RegisteredOrganizationId = recipient.Id,
            ReviewedVersionNumber = version.VersionNumber,
            SelectedBySubject = reviewer.ExternalSubject,
            SelectedAtUtc = project.PublishedAtUtc!.Value,
            CorrelationId = Guid.NewGuid().ToString("D")
        };
        db.Organizations.Add(recipient);
        db.Users.AddRange(verifier, moonAdmin);
        db.Memberships.Add(new Membership
        {
            OrganizationId = recipient.Id, UserId = verifier.Id, RoleId = SystemRoles.SupervisorId
        });
        await db.SaveChangesAsync();
        db.ProjectReceivingOrganizations.Add(association);
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, PrincipalDesignationHistory.OrganizationScope(recipient.Id), recipient.Id, verifier);
        await PrincipalAcceptanceFixture.AcceptAsync(db, "moon", null, moonAdmin);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(ApprovedProjectPublication.SystemActor,
            ApprovedProjectPublication.CompletedAction, "project", project.Id.ToString("D"), association.CorrelationId,
            OrganizationId: project.OrganizationId.ToString("D"), ProjectId: project.Id.ToString("D"),
            AfterJson: JsonSerializer.Serialize(new
            {
                project.Status, VersionId = version.Id, PlanDigest = CompleteProjectPlan.BuildReview(version).PlanDigest,
                association.AssociationId, project.PublishedAtUtc
            })));

        var account = Guid.NewGuid();
        var accountCommands = new OfficialAccountCommands(db, new FixtureAccountAdmission());
        var organizationCaller = FinanceCaller(verifier, SystemRoles.Supervisor);
        Assert.Equal("applied", (await accountCommands.ExecuteAsync(organizationCaller,
            new(recipient.Id, account, "REGISTERED", 0, Guid.NewGuid()))).Code);
        Assert.Equal("applied", (await accountCommands.ExecuteAsync(FinanceCaller(moonAdmin, SystemRoles.SystemAdmin),
            new(recipient.Id, account, "VERIFIED", 1, Guid.NewGuid()))).Code);
        var accountVerification = await db.OfficialAccountEvents.AsNoTracking()
            .SingleAsync(e => e.OrganizationId == recipient.Id && e.Kind == "VERIFIED");
        if (scenario == FundingScenario.NoReceipts)
        {
            var deadline = FundingCalendar.ClosesAtUtc(project.PublishedAtUtc!.Value);
            var early = new DirectFundingClosure(db, new FixtureClosureAdmission(), new FixedClock(deadline.AddTicks(-1)));
            Assert.Equal("funding_window_open", (await early.CloseAsync(project.Id)).Code);
            var due = new DirectFundingClosure(db, new FixtureClosureAdmission(), new FixedClock(deadline));
            var closed = await due.CloseAsync(project.Id);
            Assert.Equal("closed", closed.Code);
            Assert.NotNull(closed.AuditId);
            Assert.Equal(new DirectFundingClosureResult("already_closed", closed.AuditId, closed.Closure),
                await due.CloseAsync(project.Id));
            return closed;
        }

        var contributor = Guid.NewGuid();
        foreach (var fingerprint in new[] { new string('a', 64), new string('b', 64) })
        {
            if (stopped) contributor = Guid.NewGuid();
            var command = new ReserveContributionCommand(Guid.NewGuid(), project.Id, version.Id,
                association.AssociationId, accountVerification.Id, 100_000);
            var mobile = stopped && fingerprint[0] == 'b' ? "09000000001" : FixtureMobile;
            var contact = new RegisteredIndividualContact(project.Id, contributor, mobile, "test-contact");
            var admission = new FixtureContributionAdmission(new(command.CommandId, project.Id, version.Id,
                association.AssociationId, accountVerification.Id, contributor, "INDIVIDUAL", command.AmountRial,
                project.PublishedAtUtc!.Value, FundingCalendar.ClosesAtUtc(project.PublishedAtUtc.Value), true, true, "test-reservation", contact));
            var gateway = new FixtureCheckoutGateway(fingerprint);
            await using var services = new ServiceCollection()
                .AddSingleton<IContributionReservationAdmission>(admission)
                .AddSingleton<IDirectGatewayOrderCreator>(gateway)
                .AddSingleton<IDirectCheckoutStatusAccess, RecordedCheckoutStatusAccess>()
                .BuildServiceProvider();
            using var unconfigured = new ServiceCollection().BuildServiceProvider();
            var checkoutCaller = stopped && fingerprint[0] == 'b'
                ? new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "fixture-second-checkout-owner")], "fixture"))
                : organizationCaller;
            var input = new BeginContributionCheckout(command.CommandId, "100000");
            var unavailable = await PublicContributionEndpoints.BeginAsync(project.Id, input, organizationCaller,
                new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = unconfigured }, db, default);
            Assert.Equal(503, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(unavailable).StatusCode);
            Assert.Empty(gateway.Requests);

            async Task<DirectGatewayCheckoutResult> Checkout(BeginContributionCheckout request, int status)
            {
                var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
                var result = await PublicContributionEndpoints.BeginAsync(project.Id, request, checkoutCaller, context, db, default);
                Assert.Equal(status, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
                Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
                return Assert.IsType<DirectGatewayCheckoutResult>(
                    Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);
            }

            async Task<Microsoft.AspNetCore.Http.IResult> Status(ClaimsPrincipal caller) =>
                await DirectGatewayCheckoutStatusEndpoint.ReadAsync(project.Id, command.CommandId, caller,
                    new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services }, db, default);

            async Task<DirectGatewayCheckoutStatus> AuthorizedStatus() =>
                Assert.IsType<DirectGatewayCheckoutStatus>(
                    Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(await Status(checkoutCaller)).Value);

            var pending = await Checkout(input, 202);
            Assert.Equal("gateway_order_pending", pending.Code);
            Assert.Null(pending.RedirectUri);
            var reservation = await db.DirectContributionReservations.AsNoTracking().SingleAsync(row => row.Id == command.CommandId);
            gateway.ReceivedAtUtc = reservation.ReservedAtUtc;
            Assert.Equal("payment_pending", (await AuthorizedStatus()).Code);
            Assert.Equal(404, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(
                await Status(FinanceCaller(moonAdmin, SystemRoles.SystemAdmin))).StatusCode);

            var unauthorizedRetry = await PublicContributionEndpoints.BeginAsync(project.Id, input,
                FinanceCaller(moonAdmin, SystemRoles.SystemAdmin),
                new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services }, db, default);
            Assert.Equal(409, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(unauthorizedRetry).StatusCode);
            Assert.Single(gateway.Requests);

            var ready = await Checkout(input, 200);
            Assert.Equal("checkout_ready", ready.Code);
            Assert.Equal(gateway.ExpectedRedirect, ready.RedirectUri);
            Assert.Equal(command.CommandId, ready.ReservationId);
            Assert.Equal(2, gateway.Requests.Count);
            Assert.Equal(gateway.Requests[0], gateway.Requests[1]);
            Assert.Equal(command.AmountRial, gateway.Requests[1].AmountRial);
            Assert.Equal(account, gateway.Requests[1].AccountRef);
            Assert.Equal($"moon-reservation:{command.CommandId:N}", gateway.Requests[1].IdempotencyKey);
            Assert.Equal($"/projects/{project.Id:D}/payment-status/{command.CommandId:D}", gateway.Requests[1].ReturnPath);

            var wrongRedirect = await Checkout(input with { AmountRial = "150000" }, 409);
            Assert.Null(wrongRedirect.RedirectUri);
            Assert.Equal(2, gateway.Requests.Count);
            var recording = new DirectFundingReceiptCommands(db, new DirectGatewayReceiptAdmission(gateway));
            var receiptCommand = new RecordDirectReceiptCommand(project.Id, recipient.Id, version.Id,
                association.AssociationId, reservation.Id, Guid.NewGuid());
            Assert.Equal("receipt_evidence_unverified", (await recording.RecordAsync(organizationCaller, receiptCommand)).Code);
            gateway.Reconciled = true;
            var recorded = await recording.RecordAsync(organizationCaller, receiptCommand);
            Assert.Equal("recorded", recorded.Code);
            Assert.NotNull(recorded.ReceiptId);
            Assert.Equal("receipt_command_already_recorded", (await recording.RecordAsync(organizationCaller, receiptCommand)).Code);

            var resolution = await db.DirectReservationResolutions.AsNoTracking()
                .SingleAsync(row => row.ReservationId == reservation.Id);
            Assert.Equal(recorded.ReceiptId, resolution.ReceiptId);
            Assert.Equal(receiptCommand.CommandId, resolution.CommandId);
            Assert.Equal(new DirectGatewayCheckoutStatus("receipt_recorded", recorded.ReceiptId), await AuthorizedStatus());
            Assert.Null((await Checkout(input, 409)).RedirectUri);
        }
        Assert.Equal(2, await db.DirectFundingReceipts.CountAsync());
        if (scenario == FundingScenario.Shortfall)
        {
            var publishedAt = project.PublishedAtUtc!.Value;
            var cutoff = FundingCalendar.ClosesAtUtc(publishedAt);
            var beforeCutoff = new DirectFundingClosure(db, new FixtureClosureAdmission(), new FixedClock(cutoff.AddTicks(-1)));
            Assert.Equal("funding_window_open", (await beforeCutoff.CloseAsync(project.Id)).Code);

            var pending = new ReserveContributionCommand(Guid.NewGuid(), project.Id, version.Id,
                association.AssociationId, accountVerification.Id, 100_000);
            var pendingAdmission = new FixtureContributionAdmission(new(pending.CommandId, project.Id, version.Id,
                association.AssociationId, accountVerification.Id, contributor, "INDIVIDUAL", pending.AmountRial,
                publishedAt, cutoff, true, true, "test-awaiting-payment"));
            Assert.Equal("reserved", (await new DirectContributionReservationCommands(db, pendingAdmission)
                .ReserveAsync(organizationCaller, pending)).Code);

            var atCutoff = new DirectFundingClosure(db, new FixtureClosureAdmission(), new FixedClock(cutoff));
            Assert.Equal("pending_payment_unresolved", (await atCutoff.CloseAsync(project.Id)).Code);
            var resolve = new ResolveContributionReservationCommand(Guid.NewGuid(), pending.CommandId, recipient.Id, null);
            Assert.Equal("payment_outcome_unresolved", (await new DirectContributionReservationCommands(db, pendingAdmission)
                .ResolveAsync(organizationCaller, resolve)).Code);
            Assert.False(await db.AuditEvents.AnyAsync(row => row.Action == DirectFundingClosure.Action));

            pendingAdmission.NoPaymentConclusivelyEstablished = true;
            Assert.Equal("resolved", (await new DirectContributionReservationCommands(db, pendingAdmission)
                .ResolveAsync(organizationCaller, resolve)).Code);
            await using var services = new ServiceCollection()
                .AddDbContext<MoonDbContext>(options => options.UseNpgsql(_testConnection))
                .AddSingleton<IDirectFundingClosureAdmission>(new FixtureClosureAdmission())
                .AddSingleton<TimeProvider>(new FixedClock(cutoff))
                .BuildServiceProvider();
            await using var withoutEvidence = new ServiceCollection()
                .AddDbContext<MoonDbContext>(options => options.UseNpgsql(_testConnection))
                .BuildServiceProvider();
            await new DirectFundingClosureWorker(withoutEvidence.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<DirectFundingClosureWorker>.Instance).CloseEligibleProjectsAsync(default);
            Assert.False(await db.AuditEvents.AnyAsync(row => row.Action == DirectFundingClosure.Action));

            var worker = new DirectFundingClosureWorker(services.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<DirectFundingClosureWorker>.Instance);
            await worker.CloseEligibleProjectsAsync(default);
            await worker.CloseEligibleProjectsAsync(default);
            var shortfallClosure = await atCutoff.CloseAsync(project.Id);
            Assert.Equal("already_closed", shortfallClosure.Code);
            Assert.Single(await db.AuditEvents.AsNoTracking().Where(row => row.Action == DirectFundingClosure.Action).ToListAsync());
            return shortfallClosure;
        }

        var closure = await new DirectFundingClosure(db, new FixtureClosureAdmission()).CloseAsync(project.Id);
        Assert.Equal("closed", closure.Code);
        Assert.Equal(DirectFundingClosure.Full, closure.Closure?.Outcome);
        Assert.NotNull(closure.AuditId);
        return closure;
    }

    private async Task VerifySmsDispatchAsync(IReportArtifactStore store,
        IReadOnlyList<AuditEvent> publicationRows, Guid stageReport, Guid finalReport)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ExternalServices:Sms:ReportNotificationsEnabled"] = "true",
            ["ExternalServices:Sms:Provider"] = "SmsIr",
            ["ExternalServices:Sms:ApiKey"] = "fixture-only",
            ["ExternalServices:Sms:ReportNotificationTemplateId"] = "811872",
            ["ExternalServices:Sms:ReportPublicOrigin"] = "https://mahcsr.ir"
        }).Build();
        using var unusedKeycloakHttp = new HttpClient();
        var sms = new FixtureSmsProvider();
        var services = new ServiceCollection();
        services.AddDbContext<MoonDbContext>(options => options.UseNpgsql(_testConnection));
        services.AddSingleton(store);
        services.AddScoped<ApprovedReportPublication>();
        services.AddScoped<ReportNotificationPreparation>();
        services.AddSingleton(new KeycloakAccountClient(unusedKeycloakHttp, configuration));
        services.AddSingleton<ISmsProvider>(sms);
        await using var provider = services.BuildServiceProvider();
        ReportSmsDispatcher Dispatcher() => new(provider.GetRequiredService<IServiceScopeFactory>(),
            configuration, NullLogger<ReportSmsDispatcher>.Instance);

        Guid Completion(Guid report) => publicationRows.Single(row =>
            JsonSerializer.Deserialize<JsonElement>(row.AfterJson!).GetProperty("ReportId").GetGuid() == report).Id;
        async Task<ReportNotificationPreparationResult> Prepare(Guid completion)
        {
            await using var db = Db();
            return await new ReportNotificationPreparation(db, new ApprovedReportPublication(db, store)).PrepareAsync(completion);
        }

        var stage = Completion(stageReport);
        var attempts = await Task.WhenAll(Prepare(stage), Prepare(stage));
        Assert.Single(attempts, result => result.Code == "prepared" && result.Count == 1);
        Assert.Single(attempts, result => result.Code == "already_prepared" && result.Count == 1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var first = Dispatcher().DispatchOneAsync(timeout.Token);
        try
        {
            await sms.FirstCall.Task.WaitAsync(timeout.Token);
            Assert.False(await Dispatcher().DispatchOneAsync(timeout.Token));
        }
        finally
        {
            sms.ReleaseFirstCall.TrySetResult();
        }
        Assert.True(await first);

        var final = Completion(finalReport);
        Assert.Equal("prepared", (await Prepare(final)).Code);
        Assert.True(await Dispatcher().DispatchOneAsync(timeout.Token));
        Assert.False(await Dispatcher().DispatchOneAsync(timeout.Token));
        var requests = sms.Requests.ToArray();
        Assert.Equal(new[] { $"r/{stage:N}", $"r/{final:N}" }, requests.Select(request => request.Tokens["LINK"]));
        Assert.All(requests, request =>
        {
            Assert.Equal(FixtureMobile, request.Mobile);
            Assert.Equal("811872", request.Template);
            Assert.Equal("Fixture", request.Tokens["PROJECT"]);
            Assert.Equal(2, request.Tokens.Count);
        });

        await using var verify = Db();
        var messages = await verify.OutboxMessages.AsNoTracking()
            .Where(row => row.EventType == ReportNotificationNotice.EventType).ToListAsync();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, row =>
        {
            Assert.Equal(1, row.PublishAttempts);
            Assert.DoesNotContain(FixtureMobile, row.PayloadJson);
        });
        var accepted = Assert.Single(messages, row => row.CorrelationId == stage.ToString("D"));
        Assert.NotNull(accepted.PublishedAtUtc);
        Assert.Null(accepted.DeadLetteredAtUtc);
        var uncertain = Assert.Single(messages, row => row.CorrelationId == final.ToString("D"));
        Assert.Null(uncertain.PublishedAtUtc);
        Assert.NotNull(uncertain.DeadLetteredAtUtc);
        Assert.Equal("sms_delivery_unknown", uncertain.LastError);
    }

    private static ClaimsPrincipal FinanceCaller(AppUser user, string role) =>
        new(new ClaimsIdentity([new Claim("sub", user.ExternalSubject), new Claim("roles", role)], "fixture"));

    private sealed class FixtureAccountAdmission : IOfficialAccountAdmission
    {
        public Task<OfficialAccountCommandProof?> VerifyAsync(ClaimsPrincipal caller, OfficialAccountCommand command,
            MoonDbContext db, CancellationToken ct) =>
            Task.FromResult<OfficialAccountCommandProof?>(new(caller.FindFirstValue("sub")!, "test-account-evidence"));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixtureContributionAdmission(VerifiedContributionAdmission proof) : IContributionReservationAdmission
    {
        public bool NoPaymentConclusivelyEstablished { get; set; }

        public Task<VerifiedContributionAdmission?> VerifyAsync(ClaimsPrincipal caller, ReserveContributionCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedContributionAdmission?>(proof);

        public Task<VerifiedReservationResolution?> ResolveAsync(ClaimsPrincipal caller, ResolveContributionReservationCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedReservationResolution?>(
            new(command.CommandId, command.ReservationId, command.ReceiptId,
                caller.FindFirstValue("sub")!, "test-resolution", NoPaymentConclusivelyEstablished));
    }

    private sealed class FixtureCheckoutGateway(string fingerprint) : IDirectGatewayOrderCreator, IDirectGatewayReceiptSource
    {
        private const string Merchant = "fixture-merchant";
        private string? orderReference;
        public Uri PaymentOrigin { get; } = new("https://checkout.example.invalid");
        public Uri ExpectedRedirect => new(PaymentOrigin, $"/pay/{orderReference}");
        public List<DirectGatewayOrderRequest> Requests { get; } = [];
        public DateTimeOffset ReceivedAtUtc { get; set; }
        public bool Reconciled { get; set; }

        public Task<DirectGatewayOrderResponse?> CreateAsync(DirectGatewayOrderRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            orderReference ??= $"order-{request.ReservationId:N}";
            // Simulate acceptance followed by a lost response, then idempotent recovery.
            return Task.FromResult<DirectGatewayOrderResponse?>(Requests.Count == 1
                ? null : new(orderReference, Merchant, ExpectedRedirect));
        }

        public Task<DirectGatewayReceiptEvidence?> ReadAsync(DirectGatewayOrder binding, CancellationToken ct)
        {
            Assert.Equal(orderReference, binding.OrderReference);
            Assert.Equal(Merchant, binding.MerchantReference);
            var request = Requests[0];
            Assert.Equal(request.ReservationId, binding.ReservationId);
            return Task.FromResult<DirectGatewayReceiptEvidence?>(new(binding.ReservationId, binding.OrderReference,
                Merchant, request.AccountRef, request.AmountRial, "IRR", ReceivedAtUtc, true, fingerprint,
                "test-verification", Reconciled ? "test-reconciliation" : null));
        }
    }

    private sealed class FixtureExecutionPaymentAdmission(ExecutionPaymentIdentity identity,
        Guid startupOrganization, OfficialAccountEvent account, ClaimsPrincipal organizationCaller) : IExecutionPaymentAdmission
    {
        private const long AdvanceRial = 50_000;
        private const long StageRial = 150_000;
        private static readonly string AdvanceFingerprint = new('c', 64);
        private static readonly string StageFingerprint = new('d', 64);
        private long amount;
        private long offset;
        private string fingerprint = AdvanceFingerprint;

        public static async Task<FixtureExecutionPaymentAdmission> BeginAsync(MoonDbContext db, ClaimsPrincipal aineh,
            Guid startupOrganization, ExecutionPaymentIdentity identity)
        {
            var account = await db.OfficialAccountEvents.AsNoTracking().SingleAsync(row =>
                row.OrganizationId == identity.OrganizationId && row.Kind == OfficialAccountHistory.Verified);
            var actor = await db.Users.AsNoTracking().SingleAsync(row => row.ExternalSubject == "fixture-receipt-verifier");
            var caller = FinanceCaller(actor, SystemRoles.Supervisor);
            var fixture = new FixtureExecutionPaymentAdmission(identity, startupOrganization, account, caller);
            var payments = new DirectExecutionPayments(db, fixture);
            var advance = new AuthorizeAdvanceCommand(identity, Guid.NewGuid(), null, AdvanceRial, Guid.NewGuid());

            Assert.Equal("aineh_authority_required", (await payments.AuthorizeAdvanceAsync(caller, advance)).Code);
            var authorized = await payments.AuthorizeAdvanceAsync(aineh, advance);
            Assert.Equal("authorized", authorized.Code);
            var advanceId = Assert.IsType<Guid>(authorized.AuditId);
            Assert.Equal("advance_capacity_exceeded",
                (await payments.AuthorizeAdvanceAsync(aineh, advance with { CommandId = Guid.NewGuid() })).Code);

            var advancePayment = new RecordExecutionPaymentCommand(identity, advanceId, null, Guid.NewGuid(), Guid.NewGuid());
            fixture.amount = AdvanceRial;
            Assert.Equal("payout_authority_required", (await payments.RecordAsync(aineh, advancePayment)).Code);
            Assert.Equal("recorded", (await fixture.RecordThroughPanelAsync(db, advancePayment, 200)).Code);
            Assert.Equal("command_already_recorded", (await payments.RecordAsync(caller, advancePayment)).Code);

            fixture.amount = StageRial;
            fixture.offset = AdvanceRial;
            fixture.fingerprint = StageFingerprint;
            var stagePayment = new RecordExecutionPaymentCommand(identity, null, 1, Guid.NewGuid(), Guid.NewGuid());
            Assert.Equal("stage_performance_approval_required", (await payments.RecordAsync(caller, stagePayment)).Code);
            return fixture;
        }

        public async Task VerifyStagePaymentAsync(MoonDbContext db, Guid reportId)
        {
            var payments = new DirectExecutionPayments(db, this);
            var payment = new RecordExecutionPaymentCommand(identity, null, 1, Guid.NewGuid(), Guid.NewGuid());
            fingerprint = AdvanceFingerprint;
            Assert.Equal("bank_transaction_already_recorded", (await payments.RecordAsync(organizationCaller, payment)).Code);
            fingerprint = StageFingerprint;
            amount = StageRial + 1;
            Assert.Equal("stage_payment_capacity_exceeded", (await payments.RecordAsync(organizationCaller, payment)).Code);
            amount = StageRial;
            var statement = new OrganizationBankEvidence(StageRial, DateTimeOffset.UtcNow,
                "FIXTURE-STAGE-123", "statement", "fixture-account-statement", true);
            var result = await OrganizationBankRecording.RecordPayoutAsync(identity.OrganizationId, identity.ProjectId,
                reportId, new(payment.CommandId, AdvanceRial, statement), organizationCaller,
                new Microsoft.AspNetCore.Http.DefaultHttpContext(), db, default);
            var recorded = Assert.IsType<ExecutionPaymentResult>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);
            Assert.Equal("recorded", recorded.Code);
            var duplicate = await OrganizationBankRecording.RecordPayoutAsync(identity.OrganizationId, identity.ProjectId,
                reportId, new(Guid.NewGuid(), AdvanceRial, statement), organizationCaller,
                new Microsoft.AspNetCore.Http.DefaultHttpContext(), db, default);
            Assert.Equal(409, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(duplicate).StatusCode);

            var rows = await db.AuditEvents.AsNoTracking().Where(row => row.Action == DirectExecutionPayments.PaymentAction)
                .ToListAsync();
            Assert.Equal(2, rows.Count);
            var stage = JsonSerializer.Deserialize<RecordedExecutionPayment>(
                Assert.Single(rows, row => row.Id == recorded.AuditId).AfterJson!)!;
            Assert.Equal(StageRial, stage.AmountRial);
            Assert.Equal(AdvanceRial, stage.StageOffsetRial);
            Assert.NotNull(stage.PerformanceApprovalEventId);
        }

        private async Task<ExecutionPaymentResult> RecordThroughPanelAsync(MoonDbContext db,
            RecordExecutionPaymentCommand payment, int statusCode)
        {
            await using var services = new ServiceCollection().AddSingleton<IExecutionPaymentAdmission>(this).BuildServiceProvider();
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            var projects = await OrganizationProjectActivityEndpoints.ListProjectsAsync(identity.OrganizationId, 1,
                organizationCaller, context, db, default);
            var projectPage = Assert.IsType<OrganizationActivityPage<OrganizationProjectEntry>>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(projects).Value);
            Assert.True(Assert.Single(projectPage.Items, row => row.ProjectId == identity.ProjectId).CanRecordPayout);
            var input = new SubmitOrganizationPayout(payment.EvidenceId, payment.CommandId, payment.AdvanceAuditId, payment.StageSequence);
            using var unconfigured = new ServiceCollection().BuildServiceProvider();
            var unavailable = await OrganizationProjectActivityEndpoints.RecordPayoutAsync(identity.OrganizationId, identity.ProjectId,
                input, organizationCaller, new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = unconfigured }, db, default);
            Assert.Equal(503, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(unavailable).StatusCode);
            Assert.False(await db.AuditEvents.AnyAsync(row => row.CorrelationId == payment.CommandId.ToString("D")));

            var result = await OrganizationProjectActivityEndpoints.RecordPayoutAsync(identity.OrganizationId, identity.ProjectId,
                input, organizationCaller, context, db, default);
            Assert.Equal(statusCode, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
            return Assert.IsType<ExecutionPaymentResult>(
                Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);
        }

        public async Task AssertSettlementBlockedBeforeCompletionAsync(MoonDbContext db)
        {
            var settlement = new DirectFinancialSettlement(db, new FixtureSettlementAdmission());
            var command = new RecordSettlementReportCommand(identity, Guid.NewGuid(), new string('f', 64), Guid.NewGuid());
            Assert.Equal("settlement_history_unresolved", (await settlement.RecordAsync(organizationCaller, command)).Code);
        }

        public async Task VerifyFinancialSettlementAsync(MoonDbContext db)
        {
            var moonUser = await db.Users.AsNoTracking().SingleAsync(row => row.ExternalSubject == "fixture-account-verifier");
            var moon = FinanceCaller(moonUser, SystemRoles.SystemAdmin);
            var evidence = new FixtureSettlementAdmission();
            var settlement = new DirectFinancialSettlement(db, evidence);
            var submit = new RecordSettlementReportCommand(identity, Guid.NewGuid(), new string('f', 64), Guid.NewGuid());
            Assert.Equal("organization_settlement_authority_required", (await settlement.RecordAsync(moon, submit)).Code);
            evidence.ObligationsResolved = false;
            Assert.Equal("financial_obligations_unresolved", (await settlement.RecordAsync(organizationCaller, submit)).Code);
            evidence.ObligationsResolved = true;
            await using var services = new ServiceCollection().AddSingleton<IDirectSettlementAdmission>(evidence)
                .BuildServiceProvider();
            Microsoft.AspNetCore.Http.DefaultHttpContext Context() => new() { RequestServices = services };
            static T PanelValue<T>(Microsoft.AspNetCore.Http.IResult result) =>
                Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(result).Value);

            var orgRows = PanelValue<IReadOnlyList<SettlementPanelStatus>>(await SettlementPanelEndpoints.OrganizationAsync(
                identity.OrganizationId, organizationCaller, Context(), db, default));
            var initial = Assert.Single(orgRows, row => row.ProjectId == identity.ProjectId);
            Assert.Equal("not_recorded", initial.Status);
            Assert.True(initial.CanSubmitEvidence);
            var report = PanelValue<DirectSettlementResult>(await SettlementPanelEndpoints.SubmitAsync(
                identity.OrganizationId, identity.ProjectId, new(submit.ReportId, submit.ReportDigest, submit.CommandId),
                organizationCaller, Context(), db, default));
            Assert.Equal("reported", report.Code);
            var reportAuditId = Assert.IsType<Guid>(report.AuditId);
            await using (var tx = await db.Database.BeginTransactionAsync())
                Assert.Equal(report, await DirectFinancialSettlement.ReadCurrentAsync(db, identity));

            var verify = new VerifySettlementReportCommand(identity, reportAuditId, Guid.NewGuid());
            Assert.Equal("moon_settlement_authority_required", (await settlement.VerifyAsync(organizationCaller, verify)).Code);
            Assert.Equal("settlement_report_changed",
                (await settlement.VerifyAsync(moon, verify with { ReportAuditId = Guid.NewGuid() })).Code);
            Assert.Equal("moon_settlement_verification_required", (await settlement.VerifyAsync(moon, verify)).Code);
            evidence.MoonVerified = true;
            var pending = PanelValue<SettlementPanelStatus>(
                await SettlementPanelEndpoints.MoonAsync(identity.ProjectId, moon, Context(), db, default));
            Assert.Equal("reported", pending.Status);
            Assert.True(pending.CanVerify);
            Assert.Equal(reportAuditId, pending.ReportAuditId);
            var verified = PanelValue<DirectSettlementResult>(await SettlementPanelEndpoints.ConfirmAsync(identity.ProjectId,
                new(reportAuditId, verify.CommandId), moon, Context(), db, default));
            Assert.Equal("verified", verified.Code);
            var confirmed = PanelValue<SettlementPanelStatus>(
                await SettlementPanelEndpoints.MoonAsync(identity.ProjectId, moon, Context(), db, default));
            Assert.Equal("verified", confirmed.Status);
            Assert.False(confirmed.CanVerify);
            await using (var tx = await db.Database.BeginTransactionAsync())
                Assert.Equal(verified, await DirectFinancialSettlement.ReadCurrentAsync(db, identity));

            var verificationRow = await db.AuditEvents.AsNoTracking().SingleAsync(row =>
                row.Id == verified.AuditId && row.Action == DirectFinancialSettlement.VerifiedAction);
            var approval = JsonSerializer.Deserialize<DirectSettlementVerification>(verificationRow.AfterJson!)!;
            Assert.Equal(reportAuditId, approval.ReportAuditId);
            Assert.Equal(200_000L, approval.Snapshot.ReceivedRial);
            Assert.Equal(200_000L, approval.Snapshot.PaidRial);
        }

        public Task<VerifiedAdvanceTerms?> VerifyAdvanceAsync(ClaimsPrincipal caller, AuthorizeAdvanceCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedAdvanceTerms?>(new(
                command.CommandId, identity, command.TermId, command.StageSequence, command.AmountRial,
                AdvanceRial, new string('e', 64), "fixture-advance-terms", true));

        public Task<VerifiedExecutionPayment?> VerifyPaymentAsync(ClaimsPrincipal caller, RecordExecutionPaymentCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedExecutionPayment?>(new(
                command.CommandId, command.EvidenceId, identity, command.AdvanceAuditId, command.StageSequence,
                startupOrganization, amount, offset, account.AccountRef, account.Id, DateTimeOffset.UtcNow,
                fingerprint, "fixture-bank-payment", "fixture-bank-reconciliation", caller.FindFirstValue("sub")!));
    }

    private sealed class FixtureSettlementAdmission : IDirectSettlementAdmission
    {
        public bool ObligationsResolved { get; set; } = true;
        public bool MoonVerified { get; set; }

        public Task<VerifiedSettlementEvidence?> VerifyAsync(ClaimsPrincipal caller, DirectSettlementSnapshot snapshot,
            Guid reportId, string reportDigest, MoonDbContext db, CancellationToken ct) =>
            Task.FromResult<VerifiedSettlementEvidence?>(new(snapshot.Identity, reportId, reportDigest,
                snapshot.HistoryDigest, caller.FindFirstValue("sub")!, "fixture-settlement-evidence",
                new(HistoryComplete: true, AllFinancialObligationsResolved: ObligationsResolved,
                    ApprovedStartupClaimsPaid: true, AdvancesResolved: true, ReceiptsReconciled: true,
                    PayoutsReconciled: true, DiscrepanciesResolved: true, ResidualFundsResolved: true,
                    OrganizationApprovedReport: true, MoonVerifiedReport: MoonVerified)));
    }

    private sealed class FixtureClosureAdmission : IDirectFundingClosureAdmission
    {
        public Task<VerifiedFundingClosure?> VerifyAsync(DirectFundingSnapshot snapshot, MoonDbContext db, CancellationToken ct) =>
            Task.FromResult<VerifiedFundingClosure?>(new(snapshot.ProjectId, snapshot.HistoryDigest,
                snapshot.PublishedAtUtc, FundingCalendar.ClosesAtUtc(snapshot.PublishedAtUtc), "test-closure", true, true));
    }

    private sealed class FixtureSmsProvider : ISmsProvider
    {
        public TaskCompletionSource FirstCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public System.Collections.Concurrent.ConcurrentQueue<(string Mobile, string Template, IReadOnlyDictionary<string, string> Tokens)>
            Requests { get; } = new();
        private int calls;

        public async Task<SmsSendResult> SendOtpAsync(string destination, string template,
            IReadOnlyDictionary<string, string> tokens, CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref calls);
            Requests.Enqueue((destination, template, tokens));
            if (call != 1)
                throw new HttpRequestException("The test provider disconnected before returning an outcome.");

            FirstCall.TrySetResult();
            await ReleaseFirstCall.Task.WaitAsync(cancellationToken);
            return new(true, "fixture", null, null);
        }
    }
}
