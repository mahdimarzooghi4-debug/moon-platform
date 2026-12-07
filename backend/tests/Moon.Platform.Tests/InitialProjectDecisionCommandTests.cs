using Moon.Platform.Api.Modules.AdminManagement;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class InitialProjectDecisionCommandTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db = Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }
    private sealed class FixtureAdmission(bool authorized, string? evidence) : IInitialProjectDecisionAdmission
    {
        public Task<bool> AuthorizeAsync(ClaimsPrincipal caller, InitialProjectDecisionCommand command, MoonDbContext db, CancellationToken ct)
            => Task.FromResult(authorized);
        public Task<string?> ConfirmNoHistoricalParticipationAsync(Guid projectId, MoonDbContext db, CancellationToken ct)
            => Task.FromResult(evidence);
    }

    private sealed class ConfirmationSmsFixture : Moon.Platform.Api.Integrations.Sms.ISmsProvider
    {
        public int Calls {get;private set;}
        public string? Mobile {get;private set;}
        public IReadOnlyDictionary<string,string>? Tokens {get;private set;}
        public Task<Moon.Platform.Api.Integrations.Sms.SmsSendResult> SendOtpAsync(string destination,string template,
            IReadOnlyDictionary<string,string> tokens,CancellationToken cancellationToken=default)
        {
            Assert.Equal("341233",template);
            Calls++;Mobile=destination;Tokens=tokens;
            return Task.FromResult(new Moon.Platform.Api.Integrations.Sms.SmsSendResult(true,"fixture",null,null));
        }
    }

    private sealed class ReceiptFixture(VerifiedDirectReceipt? proof):IDirectReceiptAdmission
    {
        public Task<VerifiedDirectReceipt?> VerifyAsync(ClaimsPrincipal caller,RecordDirectReceiptCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(proof);
    }

    private sealed class ReservationFixture(VerifiedContributionAdmission? admission,VerifiedReservationResolution? resolution)
        : IContributionReservationAdmission
    {
        public Task<VerifiedContributionAdmission?> VerifyAsync(ClaimsPrincipal caller,ReserveContributionCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(admission);
        public Task<VerifiedReservationResolution?> ResolveAsync(ClaimsPrincipal caller,ResolveContributionReservationCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(resolution);
    }

    private sealed class ClosureFixture(DateTimeOffset cutoff,bool complete=true):IDirectFundingClosureAdmission
    {
        public Task<VerifiedFundingClosure?> VerifyAsync(DirectFundingSnapshot snapshot,MoonDbContext db,CancellationToken ct)=>
            Task.FromResult<VerifiedFundingClosure?>(new(snapshot.ProjectId,snapshot.HistoryDigest,snapshot.PublishedAtUtc,
                cutoff,"fixture-only-closure",complete,true));
    }
    private sealed class StartFixture(ProjectStartProof proof):IProjectStartAdmission
    {
        public Task<ProjectStartProof?> VerifyAsync(ClaimsPrincipal caller,ProjectStartAuthorizationCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult<ProjectStartProof?>(proof);
    }

    private sealed class PaymentFixture(VerifiedAdvanceTerms? advance,VerifiedExecutionPayment? payment):IExecutionPaymentAdmission
    {
        public Task<VerifiedAdvanceTerms?> VerifyAdvanceAsync(ClaimsPrincipal caller,AuthorizeAdvanceCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(advance);
        public Task<VerifiedExecutionPayment?> VerifyPaymentAsync(ClaimsPrincipal caller,RecordExecutionPaymentCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(payment);
    }
    private sealed class ReportFixture(VerifiedReportProof proof):IRecordedReportAdmission
    {
        public Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller,RecordReportCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult<VerifiedReportProof?>(proof);
    }

    private sealed class SettlementFixture(bool complete=true,bool moonVerified=true):IDirectSettlementAdmission
    {
        public Task<VerifiedSettlementEvidence?> VerifyAsync(ClaimsPrincipal caller,DirectSettlementSnapshot snapshot,
            Guid reportId,string reportDigest,MoonDbContext db,CancellationToken ct)=>
            Task.FromResult<VerifiedSettlementEvidence?>(new(snapshot.Identity,reportId,reportDigest,snapshot.HistoryDigest,
                caller.FindFirstValue("sub")!,"fixture-settlement-evidence",new FinancialSettlementFacts(
                    complete,true,true,true,true,true,true,true,true,moonVerified)));
    }

    private sealed class CorrectionFixture(bool verified=true):IDirectCorrectionAdmission
    {
        public Task<VerifiedCorrectionEvidence?> VerifyAsync(ClaimsPrincipal caller,CorrectionBaseline baseline,long correctedAmountRial,
            Guid evidenceId,Guid commandId,MoonDbContext db,CancellationToken ct)=>
            Task.FromResult<VerifiedCorrectionEvidence?>(verified?new(baseline,correctedAmountRial,evidenceId,commandId,
                caller.FindFirstValue("sub")!,"fixture-bank-correction"):null);
    }

    private sealed class StopFixture(VerifiedStoppageProof proof):IProjectStoppageAdmission
    {
        public Task<VerifiedStoppageProof?> VerifyAsync(ClaimsPrincipal caller,StopProjectCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult<VerifiedStoppageProof?>(proof);
    }
    private sealed class ResidualFixture(long remaining,bool complete=true):IStoppedResidualAdmission
    {
        public Task<VerifiedResidualReconciliation?> VerifyAsync(ClaimsPrincipal caller,ResidualReconciliationCommand cmd,
            ResidualFinancialBaseline baseline,MoonDbContext db,CancellationToken ct)=>
            Task.FromResult<VerifiedResidualReconciliation?>(new(cmd.CommandId,cmd.ProjectId,cmd.OrganizationId,cmd.StopAuditId,
                baseline.HistoryDigest,baseline.ReceivedRial,remaining,complete,true,caller.FindFirstValue("sub")!,"fixture-residual"));
    }
    private sealed class ResidualChoiceFixture(VerifiedResidualChoice proof, bool destinationEligible = false) : IResidualChoiceAdmission
    {
        public Task<VerifiedResidualChoice?> VerifyAsync(ClaimsPrincipal caller, ResidualChoiceCommand command,
            CancellationToken cancellationToken) => Task.FromResult<VerifiedResidualChoice?>(proof with { Command = command });

        public Task<bool> IsDestinationEligibleAsync(Guid projectId, MoonDbContext db,
            CancellationToken cancellationToken) => Task.FromResult(destinationEligible);
    }

    private sealed class ResidualDispositionFixture(VerifiedResidualDisposition proof) : IResidualDispositionAdmission
    {
        public Task<VerifiedResidualDisposition?> VerifyAsync(ClaimsPrincipal caller, RecordResidualDispositionCommand command,
            MoonDbContext db, CancellationToken cancellationToken) => Task.FromResult<VerifiedResidualDisposition?>(proof);
    }

    private sealed class FixedClock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }

    [Theory]
    [InlineData("APPROVE",false,false,false,false,false)]
    [InlineData("APPROVE",false,true,false,false,false)]
    [InlineData("APPROVE",false,false,true,false,false)]
    [InlineData("APPROVE",false,false,true,true,false)]
    [InlineData("APPROVE",true,false,false,false,false)]
    [InlineData("REJECT",false,false,false,false,false)]
    [InlineData("APPROVE",false,false,false,false,true)]
    [InlineData("APPROVE",false,true,false,false,true)]
    [InlineData("APPROVE",false,false,true,false,true)]
    public async Task InitialDecisionIsAtomicAndBoundToExactSubmittedPlan(string decision,bool ambiguousPublication,bool shortfall,bool stopEarly,bool wholeResidual,bool stagedManager)
    {
        var managerRole=stagedManager?AccountRoleContract.CreativeHouseManager:SystemRoles.ProductOwner;
        var managerRoleId=stagedManager?SystemRoles.CreativeHouseManagerId:SystemRoles.ProductOwnerId;
        await using var db = Db();
        var owner = new Organization { Name="Startup fixture", Type="startup" };
        var house = new Organization { Name="Aineh fixture", Type="creative_house" };
        var recipient = new Organization { Name="Recipient fixture", Type="supervisor" };
        var otherRecipient = new Organization { Name="Other fixture", Type="emdad" };
        var reviewer = new AppUser { ExternalSubject="fixture-reviewer" };
        db.Organizations.AddRange(owner,house,recipient,otherRecipient);
        var delegateUser=new AppUser {ExternalSubject="fixture-delegate"};
        db.Users.AddRange(reviewer,delegateUser);
        db.Memberships.Add(new Membership {UserId=delegateUser.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        db.Memberships.Add(new Membership {UserId=reviewer.Id,OrganizationId=house.Id,RoleId=managerRoleId});
        var project = new Project { OrganizationId=owner.Id,CreatedBySubject="fixture-startup",
            Status=ProjectStatuses.Submitted,SubmittedAtUtc=DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        var json = JsonSerializer.Serialize(new {planSchemaVersion=1,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new() {["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new() {["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["Stage"],["تاریخ شروع"]=["1"],
                ["تاریخ پایان"]=["30"],["خروجی قابل تحویل فاز"]=["Output"],["شاخص فاز"]=["KPI"],
                ["هدف و واحد شاخص فاز"]=["1 unit"],["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=["30000"],
                ["پرداخت فاز (تومان)"]=["30000"],["زمان و شرایط پرداخت فاز"]=["Terms"]},
            ["3"]=new() {["بودجه کل پروژه (تومان)"]=["30000"],["شرایط پیش‌پرداخت پروژه"]=["۵۰۰۰ تومان پس از مجوز آینه، کسر از پرداخت مرحله اول"]}
        }});
        var version = new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Fixture",
            CreatedBySubject="fixture-startup",ProposalDataJson=json,FundingTargetMinor=300000,FundingTargetCurrency="IRR",
            IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);
        await db.SaveChangesAsync();
        await db.Entry(version).ReloadAsync();
        var digest = ProjectPlanFingerprint.Compute(version);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest("fixture-startup","project.submitted","project",
            project.Id.ToString(),"fixture-submit",OrganizationId:owner.Id.ToString(),ProjectId:project.Id.ToString(),
            AfterJson:JsonSerializer.Serialize(new {VersionId=version.Id,CurrentVersionNumber=1,PlanDigest=digest,
                IsLocked=true,Status=ProjectStatuses.Submitted})));
        var command = new InitialProjectDecisionCommand(project.Id,version.Id,digest,decision,
            decision=="APPROVE"?recipient.Id:null,decision=="REJECT"?"fixture reason":null,Guid.NewGuid());
        async Task<InitialProjectDecisionResult> Run(InitialProjectDecisionCommand input, bool authorized=true,
            string? evidence="fixture-only-bank-history", string? role=null, AppUser? actor=null)
        {
            await using var writer=Db();
            var account=actor??reviewer;
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",account.ExternalSubject),
                new Claim("roles",role??(account.Id==reviewer.Id?managerRole:SystemRoles.ProductOwner))],"fixture"));
            return await new InitialProjectDecisionCommands(writer,new FixtureAdmission(authorized,evidence)).ExecuteAsync(caller,input);
        }
        Assert.Equal("aineh_authority_required",(await Run(command)).Code);
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,reviewer);
        Assert.Equal("aineh_authority_required",(await Run(command,actor:delegateUser)).Code);
        var principalCaller=new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub",reviewer.ExternalSubject),new Claim("roles",managerRole)],"fixture"));
        await using(var writer=Db())
        {
            var grant=await new ScopedCapabilityService(writer).SetAsync(principalCaller,new(
                "aineh",house.Id,delegateUser.Id,decision=="APPROVE"?"project.approve_assign":"project.reject",
                true,0,Guid.NewGuid()));
            Assert.Equal("applied",grant.Code);
        }
        var opposite=decision=="APPROVE"
            ? command with {Decision="REJECT",ReceivingOrganizationId=null,RejectionReason="fixture",CommandId=Guid.NewGuid()}
            : command with {Decision="APPROVE",ReceivingOrganizationId=recipient.Id,RejectionReason=null,CommandId=Guid.NewGuid()};
        Assert.Equal("aineh_authority_required",(await Run(opposite,actor:delegateUser)).Code);
        Assert.Equal("aineh_authority_required",(await Run(command,false)).Code);
        Assert.Equal("aineh_authority_required",(await Run(command,role:SystemRoles.SystemAdmin)).Code);
        Assert.Equal("project_version_changed",(await Run(command with {ExpectedVersionId=Guid.NewGuid()})).Code);
        Assert.Equal("project_plan_digest_changed",(await Run(command with {ExpectedPlanDigest=new string('0',64)})).Code);
        Assert.Equal("historical_participation_not_verified",(await Run(command,evidence:null)).Code);
        if(decision=="APPROVE")
            Assert.Equal("receiving_organization_invalid",(await Run(command with {ReceivingOrganizationId=owner.Id})).Code);
        Assert.Empty(await db.ProjectReceivingOrganizations.ToListAsync());
        Assert.Equal(ProjectStatuses.Submitted,(await db.Projects.AsNoTracking().SingleAsync()).Status);
        var second = command with {CommandId=Guid.NewGuid(),ReceivingOrganizationId=decision=="APPROVE"?otherRecipient.Id:null};
        using var decisionServices = new ServiceCollection().AddSingleton<IInitialProjectDecisionAdmission>(
            new FixtureAdmission(true, "fixture-only-bank-history")).BuildServiceProvider();
        using var noDecisionEvidence = new ServiceCollection().BuildServiceProvider();
        var panelActor = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",delegateUser.ExternalSubject),
            new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
        await using (var writer = Db())
        {
            var context = new DefaultHttpContext { RequestServices = decisionServices };
            var preview = await ProjectOrganizationReviewEndpoints.ReadAsync(project.Id, panelActor, context, writer, default);
            var review = Assert.IsType<ProjectOrganizationReviewView>(Assert.IsAssignableFrom<IValueHttpResult>(preview).Value);
            Assert.Equal(decision == "APPROVE", review.Actions?.CanApprove);
            Assert.Equal(decision == "REJECT", review.Actions?.CanReject);
            var unavailable = await ProjectOrganizationReviewEndpoints.RecordDecisionAsync(project.Id,
                new(command.ExpectedVersionId, command.ExpectedPlanDigest, command.Decision, command.ReceivingOrganizationId,
                    command.RejectionReason, command.CommandId), panelActor,
                new DefaultHttpContext { RequestServices = noDecisionEvidence }, writer, default);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsAssignableFrom<IStatusCodeHttpResult>(unavailable).StatusCode);
        }

        async Task<InitialProjectDecisionResult> RunFromPanel(InitialProjectDecisionCommand input)
        {
            await using var writer = Db();
            var response = await ProjectOrganizationReviewEndpoints.RecordDecisionAsync(project.Id,
                new(input.ExpectedVersionId, input.ExpectedPlanDigest, input.Decision, input.ReceivingOrganizationId,
                    input.RejectionReason, input.CommandId), panelActor,
                new DefaultHttpContext { RequestServices = decisionServices }, writer, default);
            return Assert.IsType<InitialProjectDecisionResult>(Assert.IsAssignableFrom<IValueHttpResult>(response).Value);
        }

        if(stagedManager)
        {
            var mixed=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
                new Claim("roles",managerRole),new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
            await using var reader=Db();
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                await ProjectLifecyclePanelEndpoints.ListAinehAsync(1,mixed,new DefaultHttpContext(),reader,default));
            Assert.Equal("aineh_authority_required",(await Run(command,role:SystemRoles.ProductOwner)).Code);
        }
        var outcomes=await Task.WhenAll(RunFromPanel(command),Run(second,actor:delegateUser));
        Assert.Single(outcomes,x=>x.Succeeded);
        Assert.Single(outcomes,x=>x.Code=="project_not_submitted");
        var stored=await db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal(owner.Id,stored.OrganizationId);
        Assert.Null(stored.PublishedAtUtc);
        Assert.Equal(decision=="APPROVE"?ProjectStatuses.Approved:ProjectStatuses.Rejected,stored.Status);
        Assert.Equal(decision=="APPROVE"?1:0,await db.ProjectReceivingOrganizations.CountAsync());
        Assert.Equal(decision=="APPROVE"?1:0,await db.AuditEvents.CountAsync(x=>x.Action=="project.publication_requested"));
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action=="project.initial_approval"||x.Action=="project.initial_rejection"));
        Assert.Equal(delegateUser.ExternalSubject,(await db.AuditEvents.AsNoTracking().SingleAsync(x=>x.Action=="project.initial_approval"||x.Action=="project.initial_rejection")).ActorSubject);
        if(ambiguousPublication)
        {
            var request=await db.AuditEvents.AsNoTracking().SingleAsync(x=>x.Action==ApprovedProjectPublication.RequestedAction);
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(request.ActorSubject,request.Action,
                request.SubjectType,request.SubjectId,request.CorrelationId,OrganizationId:request.OrganizationId,
                ProjectId:request.ProjectId,AfterJson:request.AfterJson));
        }
        async Task<ApprovedProjectPublicationResult> Publish()
        {
            await using var writer=Db();
            return await new ApprovedProjectPublication(writer).PublishAsync(project.Id);
        }
        if(decision=="APPROVE" && !ambiguousPublication)
        {
            using var publicationServices = new ServiceCollection().AddDbContext<MoonDbContext>(options => options.UseNpgsql(_testConnection))
                .AddScoped<ApprovedProjectPublication>().BuildServiceProvider();
            var worker = new ApprovedProjectPublicationWorker(publicationServices.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ApprovedProjectPublicationWorker>.Instance);
            using var activation = new ServiceCollection().AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Projects:AutomaticPublicationEnabled"] = "true" })
                .Build()).BuildServiceProvider();
            await using (var reader = Db())
            {
                var inactive = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller,
                    new DefaultHttpContext(), reader, default);
                Assert.Equal("awaiting_activation", Assert.IsType<ProjectLifecycleView>(
                    Assert.IsAssignableFrom<IValueHttpResult>(inactive).Value).PublicationStatus);
                var queued = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller,
                    new DefaultHttpContext { RequestServices = activation }, reader, default);
                Assert.Equal("queued", Assert.IsType<ProjectLifecycleView>(
                    Assert.IsAssignableFrom<IValueHttpResult>(queued).Value).PublicationStatus);
            }
            await Task.WhenAll(worker.DispatchPendingAsync(default), worker.DispatchPendingAsync(default));
            Assert.Equal("already_published", (await Publish()).Code);
            await using (var reader = Db())
            {
                var publishedViewResponse = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller,
                    new DefaultHttpContext(), reader, default);
                var lifecycle = Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(publishedViewResponse).Value);
                Assert.Equal("published", lifecycle.PublicationStatus);
                Assert.NotNull(lifecycle.PublishedAtUtc);
            }
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action==ApprovedProjectPublication.CompletedAction));
            var card=Assert.Single(await PublicProjectCatalog.ListAsync(db,project.Id));
            Assert.NotNull(card.TargetMinor);
            Assert.Null(card.RaisedMinor);
            Assert.Null(card.FundingPercent);
            // Exact actual bank receipts are not subject to initiation rounding
            // or capacity; excess must remain observable for later refund.
            var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleAsync();
            var officer=new AppUser{ExternalSubject="fixture-bank-reviewer", DisplayName="Fixture certificate issuer"};
            db.Users.Add(officer);
            db.Memberships.Add(new Membership{UserId=officer.Id,OrganizationId=association.RegisteredOrganizationId,
                RoleId=SystemRoles.SupervisorId});
            await db.SaveChangesAsync();
            await PrincipalAcceptanceFixture.AcceptAsync(db,
                PrincipalDesignationHistory.OrganizationScope(association.RegisteredOrganizationId),
                association.RegisteredOrganizationId,officer);
            var bankAccount=Guid.NewGuid();
            var registration=new OfficialAccountEvent{OrganizationId=association.RegisteredOrganizationId,Revision=1,
                Kind=OfficialAccountHistory.Registered,AccountRef=bankAccount,ActorSubject=officer.ExternalSubject,
                EvidenceRef="fixture-registration",CorrelationId=Guid.NewGuid().ToString(),OccurredAtUtc=DateTimeOffset.UtcNow};
            db.OfficialAccountEvents.Add(registration);await db.SaveChangesAsync();
            var verified=new OfficialAccountEvent{OrganizationId=association.RegisteredOrganizationId,Revision=2,
                PreviousEventId=registration.Id,Kind=OfficialAccountHistory.Verified,AccountRef=bankAccount,
                ActorSubject="fixture-moon",EvidenceRef="fixture-verification",CorrelationId=Guid.NewGuid().ToString(),
                OccurredAtUtc=DateTimeOffset.UtcNow};
            db.OfficialAccountEvents.Add(verified);await db.SaveChangesAsync();
            var receiptCommand=new RecordDirectReceiptCommand(project.Id,association.RegisteredOrganizationId,version.Id,
                association.AssociationId,Guid.NewGuid(),Guid.NewGuid());
            var receiptProof=new VerifiedDirectReceipt(receiptCommand.EvidenceId,project.Id,association.RegisteredOrganizationId,
                version.Id,association.AssociationId,bankAccount,verified.Id,Guid.NewGuid(),"INDIVIDUAL",100_001,
                DateTimeOffset.UtcNow,new string('a',64),"fixture-bank-evidence","fixture-reconciliation",officer.ExternalSubject);
            async Task<RecordDirectReceiptResult> Record(RecordDirectReceiptCommand input,VerifiedDirectReceipt? proof,string role=SystemRoles.Supervisor)
            {
                await using var writer=Db();
                var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),new Claim("roles",role)],"fixture"));
                return await new DirectFundingReceiptCommands(writer,new ReceiptFixture(proof)).RecordAsync(caller,input);
            }
            Assert.Equal("receipt_authority_required",(await Record(receiptCommand,receiptProof,SystemRoles.SystemAdmin)).Code);
            Assert.Equal("receipt_evidence_unverified",(await Record(receiptCommand,null)).Code);
            Assert.Equal("receipt_account_unverified",(await Record(receiptCommand,receiptProof with {AccountRef=Guid.NewGuid()})).Code);
            var guest=new RegisteredIndividualContact(project.Id,receiptProof.ContributorRef,"09000000000","fixture-guest-source");
            var guestProof=receiptProof with {IndividualContact=guest};
            var receiptInput=new RegisterOrganizationReceipt(project.Id,version.Id,association.AssociationId,
                receiptCommand.EvidenceId,receiptCommand.CommandId);
            var receiptCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),
                new Claim("roles",SystemRoles.Supervisor)],"fixture"));
            using var noReceiptSource=new ServiceCollection().BuildServiceProvider();
            using var receiptSource=new ServiceCollection().AddSingleton<IDirectReceiptAdmission>(new ReceiptFixture(guestProof)).BuildServiceProvider();
            await using(var writer=Db())
            {
                var disabled=new DefaultHttpContext{RequestServices=noReceiptSource};
                Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await OrganizationReceiptEndpoints.RecordAsync(
                    association.RegisteredOrganizationId,receiptInput,receiptCaller,disabled,writer,default)).StatusCode);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OrganizationReceiptEndpoints.RecordAsync(
                    association.RegisteredOrganizationId,receiptInput,principalCaller,disabled,writer,default));
                Assert.Empty(await writer.DirectFundingReceipts.ToListAsync());
            }
            Assert.Equal("individual_contact_evidence_mismatch",(await Record(receiptCommand,
                guestProof with {IndividualContact=guest with {ProjectId=Guid.NewGuid()}})).Code);
            async Task<string> RecordThroughPanel()
            {
                await using var writer=Db();
                var response=await OrganizationReceiptEndpoints.RecordAsync(association.RegisteredOrganizationId,receiptInput,
                    receiptCaller,new DefaultHttpContext{RequestServices=receiptSource},writer,default);
                if(Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode==200)
                    return Assert.IsType<RecordDirectReceiptResult>(Assert.IsAssignableFrom<IValueHttpResult>(response).Value).Code;
                return JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(response).Value).Contains("bank_transaction_already_recorded",StringComparison.Ordinal)
                    ?"bank_transaction_already_recorded":"unexpected";
            }
            var receipts=await Task.WhenAll(RecordThroughPanel(),Task.Run(async()=> (await Record(
                receiptCommand with {CommandId=Guid.NewGuid()},guestProof)).Code));
            Assert.Single(receipts,x=>x=="recorded");
            Assert.Single(receipts,x=>x=="bank_transaction_already_recorded");
            await using(var reader=Db())
            {
                await using var tx=await reader.Database.BeginTransactionAsync();
                Assert.Equal(guest.Mobile,await IndividualReceiptContact.ResolveAsync(reader,project.Id,guest.ContributorRef));
                Assert.Null(await IndividualReceiptContact.ResolveAsync(reader,Guid.NewGuid(),guest.ContributorRef));
                Assert.Null(await IndividualReceiptContact.ResolveAsync(reader,project.Id,Guid.NewGuid()));
            }
            Assert.DoesNotContain(guest.Mobile,JsonSerializer.Serialize(await db.AuditEvents.AsNoTracking().ToListAsync()));
            var receipt=await db.DirectFundingReceipts.AsNoTracking().SingleAsync();
            Assert.Equal(100_001L,receipt.AmountRial);
            await using (var reader = Db())
            {
                var context = new DefaultHttpContext { RequestServices = noReceiptSource };
                var projectsResult = await OrganizationPanelEndpoints.ListProjectsAsync(
                    association.RegisteredOrganizationId, receiptCaller, context, reader, default);
                var projectRows = Assert.IsAssignableFrom<IEnumerable<OrganizationPanelProject>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(projectsResult).Value);
                Assert.Equal(project.Id, Assert.Single(projectRows).ProjectId);

                var detailsResult = await OrganizationPanelEndpoints.GetProjectAsync(
                    association.RegisteredOrganizationId, project.Id, receiptCaller, context, reader, default);
                var details = Assert.IsType<OrganizationPanelProjectDetails>(
                    Assert.IsAssignableFrom<IValueHttpResult>(detailsResult).Value);
                Assert.True(details.FinanceAvailable);
                Assert.Equal<decimal?>(100_001m, details.ReceivedMinor);
                Assert.Equal("individual", Assert.Single(details.FinanceEntries).ContributorType);

                var releaseResult = await OrganizationPanelEndpoints.ListReleaseRequestsAsync(
                    association.RegisteredOrganizationId, receiptCaller, context, reader, default);
                Assert.Empty(Assert.IsAssignableFrom<IEnumerable<OrganizationPanelReleaseRequest>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(releaseResult).Value));
            }
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action=="funding.direct_receipt.reconciled"));
            Assert.Empty(await db.FundingPayments.ToListAsync());
            Assert.Empty(await db.LedgerJournals.ToListAsync());
            await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM moon.direct_funding_receipts"));
            Assert.Null(Assert.Single(await PublicProjectCatalog.ListAsync(db,project.Id)).RaisedMinor);
            if(stopEarly)
            {
                var secondReceipt=receiptCommand with{CommandId=Guid.NewGuid(),EvidenceId=Guid.NewGuid()};
                Assert.Equal("recorded",(await Record(secondReceipt,receiptProof with{EvidenceId=secondReceipt.EvidenceId,
                    ContributorRef=Guid.NewGuid(),AmountRial=100001,ReceivedAtUtc=DateTimeOffset.UtcNow,
                    TransactionFingerprint=new string('7',64)})).Code);
                var stopCmd=new StopProjectCommand(project.Id,version.Id,digest,association.AssociationId,"Fixture stop",Guid.NewGuid());
                var stopProof=new VerifiedStoppageProof(reviewer.ExternalSubject,version.Id,digest,association.AssociationId,
                    association.RegisteredOrganizationId,"fixture-only-stop",Guid.NewGuid(),new string('8',64));
                using var stopPanelServices = new ServiceCollection().AddSingleton<IProjectStoppageAdmission>(new StopFixture(stopProof))
                    .BuildServiceProvider();
                await using (var writer = Db())
                {
                    var context = new DefaultHttpContext { RequestServices = stopPanelServices };
                    var before = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller, context, writer, default);
                    Assert.True(Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(before).Value)
                        .ExecutionActions?.CanStop == true);
                    var stoppedFromPanel = await ProjectLifecyclePanelEndpoints.StopAsync(project.Id,
                        new(stopCmd.ExpectedVersionId, stopCmd.ExpectedPlanDigest, stopCmd.ExpectedAssociationId, stopCmd.Reason, stopCmd.CommandId),
                        principalCaller, context, writer, default);
                    Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stoppedFromPanel).StatusCode);
                    var after = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller, context, writer, default);
                    Assert.Null(Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(after).Value).ExecutionActions);
                }
                var stopAudit = await db.AuditEvents.AsNoTracking().SingleAsync(x => x.Action == "execution.project.stopped");
                var stopped = new StopProjectResult("applied", stopAudit.Id);
                await using (var writer = Db())
                {
                    var organizationCaller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),
                        new Claim("roles",SystemRoles.Supervisor)],"fixture"));
                    var outcome = await OrganizationProjectActivityEndpoints.ListProjectsAsync(association.RegisteredOrganizationId,
                        1, organizationCaller, new DefaultHttpContext(), writer, default);
                    var projects = Assert.IsType<OrganizationActivityPage<OrganizationProjectEntry>>(
                        Assert.IsAssignableFrom<IValueHttpResult>(outcome).Value);
                    Assert.Equal("stopped", Assert.Single(projects.Items).Status);
                    Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                        await OrganizationProjectActivityEndpoints.ListProjectsAsync(Guid.NewGuid(), 1,
                            organizationCaller, new DefaultHttpContext(), writer, default));
                }
                var residualCmd=new ResidualReconciliationCommand(project.Id,association.RegisteredOrganizationId,stopped.StopAuditId!.Value,Guid.NewGuid());
                var residualCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),
                    new Claim("roles",SystemRoles.Supervisor)],"fixture"));
                async Task<OrganizationStoppedEntry> ReadStopped()
                {
                    await using var writer = Db();
                    var response = await OrganizationProjectActivityEndpoints.ListStoppedAsync(association.RegisteredOrganizationId,
                        1, residualCaller, new DefaultHttpContext(), writer, default);
                    return Assert.Single(Assert.IsType<OrganizationActivityPage<OrganizationStoppedEntry>>(
                        Assert.IsAssignableFrom<IValueHttpResult>(response).Value).Items);
                }

                Assert.Equal("not_recorded", (await ReadStopped()).ReconciliationStatus);
                await using (var writer = Db())
                    Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                        await OrganizationProjectActivityEndpoints.ListStoppedAsync(Guid.NewGuid(), 1,
                            residualCaller, new DefaultHttpContext(), writer, default));
                async Task<ResidualReconciliationResult> Reconcile(ClaimsPrincipal who,ResidualReconciliationCommand input,long remaining,bool complete=true)
                {
                    await using var writer=Db();
                    return await new DirectStoppedResidual(writer,new ResidualFixture(remaining,complete)).RecordAsync(who,input);
                }
                Assert.Equal("residual_organization_authority_required",(await Reconcile(principalCaller,residualCmd,100001)).Code);
                Assert.Equal("residual_financial_history_unverified",(await Reconcile(residualCaller,residualCmd with{StopAuditId=Guid.NewGuid()},100001)).Code);
                Assert.Equal("residual_evidence_unverified",(await Reconcile(residualCaller,residualCmd,100001,false)).Code);
                Assert.Equal("residual_evidence_unverified",(await Reconcile(residualCaller,residualCmd,200003)).Code);
                var remaining = wholeResidual ? 100000L : 100001L;
                var residuals=await Task.WhenAll(Reconcile(residualCaller,residualCmd,remaining),
                    Reconcile(residualCaller,residualCmd with{CommandId=Guid.NewGuid()},remaining));
                var reconciled=Assert.Single(residuals,x=>x.Code=="reconciled");
                Assert.Single(residuals,x=>x.Code=="already_reconciled");
                Assert.Equal(200002L,reconciled.Record!.ReceivedRial);
                if (!wholeResidual)
                    Assert.All(reconciled.Record.Shares,x=>{Assert.Equal("100001",x.Numerator);Assert.Equal("2",x.Denominator);Assert.Null(x.WholeRial);});

                var choice = new ResidualChoiceCommand(Guid.NewGuid(), project.Id, association.RegisteredOrganizationId,
                    stopped.StopAuditId.Value, reconciled.AuditId!.Value, ResidualInstructionKinds.Return, null);
                var choiceClock = new FixedClock(DateTimeOffset.UtcNow);
                var contributor = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "fixture-contributor")], "fixture"));
                var choiceProof = new VerifiedResidualChoice(choice, "fixture-contributor",
                    reconciled.Record.Shares[0].ContributorRef, "fixture-notice", choiceClock.GetUtcNow().AddDays(4));
                async Task<ResidualChoiceResult> Choose(ResidualChoiceCommand input, VerifiedResidualChoice evidence)
                {
                    await using var writer = Db();
                    return await new DirectResidualChoices(writer, new ResidualChoiceFixture(evidence), choiceClock)
                        .RecordAsync(contributor, input);
                }

                Assert.Equal("contributor_share_not_found", (await Choose(choice, choiceProof with { ContributorRef = "other" })).Code);
                if (wholeResidual)
                {
                    Assert.Equal("deadline_boundary_policy_required", (await Choose(choice,
                        choiceProof with { DecisionDeadlineUtc = choiceClock.GetUtcNow() })).Code);
                    Assert.Equal("same_organization_destination_required", (await Choose(choice with
                        { Kind = ResidualInstructionKinds.Transfer, DestinationProjectId = project.Id }, choiceProof)).Code);
                    var responses = await Task.WhenAll(Choose(choice, choiceProof), Choose(choice, choiceProof));
                    var created = Assert.Single(responses, x => x.Code == "recorded");
                    Assert.Equal(created.AuditId, Assert.Single(responses, x => x.Code == "already_recorded").AuditId);
                    Assert.Equal(new ResidualChoiceResult("already_recorded", created.AuditId), await Choose(choice, choiceProof));
                    var disposition = new RecordResidualDispositionCommand(Guid.NewGuid(), project.Id,
                        association.RegisteredOrganizationId, stopped.StopAuditId.Value, reconciled.AuditId!.Value,
                        created.AuditId!.Value, null, null, null, Guid.NewGuid());
                    var paymentTime = DateTimeOffset.UtcNow;
                    var returnShare = reconciled.Record.Shares[0];
                    var returnProof = new VerifiedResidualDisposition(disposition, officer.ExternalSubject,
                        returnShare.ContributorRef, returnShare.WholeRial!.Value, bankAccount, verified.Id,
                        paymentTime, new string('d', 64), null, "fixture-bank-return", "fixture-bank-reconciliation");
                    async Task<ResidualDispositionResult> Return(ClaimsPrincipal who, VerifiedResidualDisposition proof)
                    {
                        await using var writer = Db();
                        return await new DirectResidualDisposition(writer, new ResidualDispositionFixture(proof),
                            new FixedClock(paymentTime.AddMinutes(1))).RecordAsync(who, proof.Command);
                    }

                    Assert.Equal("payout_authority_required", (await Return(contributor, returnProof)).Code);
                    Assert.Equal("residual_disposition_evidence_unverified",
                        (await Return(residualCaller, returnProof with { AmountRial = returnProof.AmountRial - 1 })).Code);
                    var returns = await Task.WhenAll(Return(residualCaller, returnProof), Return(residualCaller, returnProof));
                    var returned = Assert.Single(returns, x => x.Code == "recorded");
                    Assert.Equal(returned.AuditId, Assert.Single(returns, x => x.Code == "already_recorded").AuditId);
                    Assert.Equal("residual_disposition_already_recorded", (await Return(residualCaller, returnProof with
                        { Command = disposition with { CommandId = Guid.NewGuid() } })).Code);
                    Assert.Equal("instruction_already_recorded", (await Choose(choice with
                        { CommandId = Guid.NewGuid(), Kind = ResidualInstructionKinds.DelegateAineh }, choiceProof)).Code);
                    var delegateChoice = choice with { CommandId = Guid.NewGuid(), Kind = ResidualInstructionKinds.DelegateAineh };
                    var delegation = await Choose(delegateChoice,
                        choiceProof with { ContributorRef = reconciled.Record.Shares[1].ContributorRef });
                    Assert.Equal("recorded", delegation.Code);
                    var selection = new DelegatedResidualSelectionCommand(Guid.NewGuid(), project.Id,
                        association.RegisteredOrganizationId, stopped.StopAuditId.Value, reconciled.AuditId!.Value,
                        delegation.AuditId!.Value, project.Id);
                    async Task<ResidualChoiceResult> Select(ClaimsPrincipal who, DelegatedResidualSelectionCommand input, bool eligible = true)
                    {
                        await using var writer = Db();
                        return await new DirectResidualChoices(writer, new ResidualChoiceFixture(choiceProof, eligible), choiceClock)
                            .SelectDelegatedDestinationAsync(who, input);
                    }

                    Assert.Equal("aineh_principal_required", (await Select(contributor, selection)).Code);
                    Assert.Equal("verified_delegation_required",
                        (await Select(principalCaller, selection with { DelegationAuditId = created.AuditId!.Value })).Code);
                    Assert.Equal("same_organization_destination_required", (await Select(principalCaller, selection)).Code);
                    Assert.Equal(2, await db.AuditEvents.CountAsync(x => x.Action == DirectResidualChoices.Action));
                    Assert.Empty(await db.AuditEvents.Where(x => x.Action == DirectResidualChoices.SelectionAction).ToListAsync());

                    var destination = new Project { OrganizationId = owner.Id, CreatedBySubject = "fixture-startup",
                        Status = ProjectStatuses.Submitted, SubmittedAtUtc = DateTimeOffset.UtcNow };
                    var destinationVersion = new ProjectVersion { ProjectId = destination.Id, VersionNumber = 1,
                        Title = "Replacement fixture", CreatedBySubject = "fixture-startup", ProposalDataJson = json,
                        FundingTargetMinor = 300000, FundingTargetCurrency = "IRR",
                        IsLocked = true, LockedAtUtc = DateTimeOffset.UtcNow };
                    db.Projects.Add(destination);
                    db.ProjectVersions.Add(destinationVersion);
                    await db.SaveChangesAsync();
                    await db.Entry(destinationVersion).ReloadAsync();
                    var destinationDigest = ProjectPlanFingerprint.Compute(destinationVersion);
                    await new AuditWriter(db).AppendAsync(new AuditWriteRequest("fixture-startup", "project.submitted",
                        "project", destination.Id.ToString(), Guid.NewGuid().ToString(), OrganizationId: owner.Id.ToString(),
                        ProjectId: destination.Id.ToString(), AfterJson: JsonSerializer.Serialize(new
                        {
                            VersionId = destinationVersion.Id, CurrentVersionNumber = 1, PlanDigest = destinationDigest,
                            IsLocked = true, Status = ProjectStatuses.Submitted
                        })));
                    Assert.True((await Run(command with { ProjectId = destination.Id, ExpectedVersionId = destinationVersion.Id,
                        ExpectedPlanDigest = destinationDigest, ReceivingOrganizationId = association.RegisteredOrganizationId,
                        CommandId = Guid.NewGuid() })).Succeeded);
                    await using (var writer = Db())
                        Assert.Equal("published", (await new ApprovedProjectPublication(writer).PublishAsync(destination.Id)).Code);

                    var validSelection = selection with { DestinationProjectId = destination.Id };
                    Assert.Equal("destination_capacity_not_verified", (await Select(principalCaller, validSelection, false)).Code);
                    var selections = await Task.WhenAll(Select(principalCaller, validSelection), Select(principalCaller, validSelection));
                    var selected = Assert.Single(selections, x => x.Code == "recorded");
                    var retried = Assert.Single(selections, x => x.Code == "already_recorded");
                    Assert.Equal(selected.AuditId, retried.AuditId);
                    Assert.NotNull(selected.ReservationAuditId);
                    Assert.Equal(selected.ReservationAuditId, retried.ReservationAuditId);
                    Assert.Equal("delegated_destination_already_selected",
                        (await Select(principalCaller, validSelection with { CommandId = Guid.NewGuid() })).Code);
                    Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.Action == DirectResidualChoices.SelectionAction));
                    Assert.Empty(await db.DirectContributionReservations.Where(x => x.ProjectId == destination.Id).ToListAsync());
                    Assert.Empty(await db.DirectFundingReceipts.Where(x => x.ProjectId == destination.Id).ToListAsync());

                    var destinationAssociation = await db.ProjectReceivingOrganizations.AsNoTracking()
                        .SingleAsync(x => x.ProjectId == destination.Id);
                    var destinationPublished = await db.Projects.AsNoTracking().Where(x => x.Id == destination.Id)
                        .Select(x => x.PublishedAtUtc).SingleAsync();
                    var ordinary = new ReserveContributionCommand(Guid.NewGuid(), destination.Id, destinationVersion.Id,
                        destinationAssociation.AssociationId, verified.Id, 300000);
                    var ordinaryProof = new VerifiedContributionAdmission(ordinary.CommandId, destination.Id,
                        destinationVersion.Id, destinationAssociation.AssociationId, verified.Id, Guid.NewGuid(), "INDIVIDUAL",
                        ordinary.AmountRial, destinationPublished!.Value, FundingCalendar.ClosesAtUtc(destinationPublished!.Value),
                        true, true, "fixture-ordinary-destination");
                    await using (var writer = Db())
                        Assert.Equal("funding_capacity_exceeded",
                            (await new DirectContributionReservationCommands(writer, new ReservationFixture(ordinaryProof, null))
                                .ReserveAsync(contributor, ordinary)).Code);

                    var transferCommand = new RecordDirectReceiptCommand(destination.Id,
                        association.RegisteredOrganizationId, destinationVersion.Id, destinationAssociation.AssociationId,
                        Guid.NewGuid(), Guid.NewGuid());
                    var transferShare = reconciled.Record.Shares[1];
                    var heldIdentity = transferShare.ContributorRef.Split(':');
                    var transferCredit = receiptProof with
                    {
                        EvidenceId = transferCommand.EvidenceId, ProjectId = destination.Id,
                        ProjectVersionId = destinationVersion.Id, AssociationId = destinationAssociation.AssociationId,
                        ContributorRef = Guid.Parse(heldIdentity[1]), ContributorKind = heldIdentity[0],
                        AmountRial = transferShare.WholeRial!.Value, ReceivedAtUtc = DateTimeOffset.UtcNow,
                        TransactionFingerprint = new string('f', 64)
                    };
                    var credited = await Record(transferCommand, transferCredit);
                    Assert.Equal("recorded", credited.Code);
                    var credit = await db.DirectFundingReceipts.AsNoTracking().SingleAsync(x => x.Id == credited.ReceiptId);
                    var transfer = new RecordResidualDispositionCommand(Guid.NewGuid(), project.Id,
                        association.RegisteredOrganizationId, stopped.StopAuditId.Value, reconciled.AuditId!.Value,
                        delegation.AuditId!.Value, selected.AuditId, selected.ReservationAuditId, destination.Id, Guid.NewGuid());
                    var transferProof = new VerifiedResidualDisposition(transfer, officer.ExternalSubject,
                        transferShare.ContributorRef, credit.AmountRial, bankAccount, verified.Id, credit.ReceivedAtUtc,
                        credit.TransactionFingerprint, credit.Id, "fixture-transfer", "fixture-transfer-reconciliation");
                    await using (var writer = Db())
                        Assert.Equal("recorded", (await new DirectResidualDisposition(writer,
                            new ResidualDispositionFixture(transferProof), TimeProvider.System).RecordAsync(residualCaller, transfer)).Code);

                    var remainingReservation = ordinary with { CommandId = Guid.NewGuid(), AmountRial = 250000 };
                    await using (var writer = Db())
                        Assert.Equal("reserved", (await new DirectContributionReservationCommands(writer,
                            new ReservationFixture(ordinaryProof with { CommandId = remainingReservation.CommandId,
                                AmountRial = remainingReservation.AmountRial }, null)).ReserveAsync(contributor, remainingReservation)).Code);
                }
                else
                {
                    Assert.Equal("exact_payable_share_required", (await Choose(choice, choiceProof)).Code);
                    Assert.Empty(await db.AuditEvents.Where(x => x.Action == DirectResidualChoices.Action).ToListAsync());
                }
                await using(var writer=Db())
                {
                    await using var tx=await writer.Database.BeginTransactionAsync();
                    Assert.Equal("already_reconciled",(await DirectStoppedResidual.ReadCurrentAsync(writer,project.Id,
                        association.RegisteredOrganizationId,stopped.StopAuditId.Value)).Code);
                }
                var stoppedOverview = await ReadStopped();
                Assert.Equal("reconciled", stoppedOverview.ReconciliationStatus);
                Assert.Equal(2, stoppedOverview.ShareCount);
                Assert.Equal(wholeResidual ? 1 : 0, stoppedOverview.RecordedReturns);
                Assert.Equal(wholeResidual ? 1 : 0, stoppedOverview.RecordedTransfers);
                Assert.Empty(await db.FundingPayments.ToListAsync());
                return;
            }
            var published=(await db.Projects.AsNoTracking().SingleAsync()).PublishedAtUtc!.Value;
            var reserve=new ReserveContributionCommand(Guid.NewGuid(),project.Id,version.Id,association.AssociationId,verified.Id,100000);
            var reservationProof=new VerifiedContributionAdmission(reserve.CommandId,project.Id,version.Id,association.AssociationId,
                verified.Id,receipt.ContributorRef,"INDIVIDUAL",reserve.AmountRial,published,FundingCalendar.ClosesAtUtc(published),true,true,"fixture-window",guest);
            async Task<DirectReservationResult> Reserve(ReserveContributionCommand input,VerifiedContributionAdmission? evidence)
            {
                await using var writer=Db();
                return await new DirectContributionReservationCommands(writer,new ReservationFixture(evidence,null))
                    .ReserveAsync(new ClaimsPrincipal(),input);
            }
            Assert.Equal("contribution_evidence_unverified",(await Reserve(reserve,null)).Code);
            Assert.Equal("individual_contact_evidence_mismatch",(await Reserve(reserve,reservationProof with
                {IndividualContact=guest with {Mobile="09100000000"}})).Code);
            var otherRef=Guid.NewGuid();
            Assert.Equal("individual_contact_evidence_mismatch",(await Reserve(reserve,reservationProof with
                {ContributorRef=otherRef,IndividualContact=guest with {ContributorRef=otherRef}})).Code);
            Assert.Equal("contribution_increment_invalid",(await Reserve(reserve with {AmountRial=100001},
                reservationProof with {AmountRial=100001})).Code);
            var competing=reserve with {CommandId=Guid.NewGuid()};
            await using(var reader=Db())
            {
                var view=Assert.IsType<PublicContributionOptions>(Assert.IsAssignableFrom<IValueHttpResult>(
                    await PublicContributionEndpoints.ReadAsync(project.Id,new DefaultHttpContext(),reader,default)).Value);
                Assert.False(view.CanInitiate);Assert.Equal("payment_source_unavailable",view.Status);
                Assert.Equal("199999",view.RecordedRemainingRial);
            }
            var attempts=await Task.WhenAll(Reserve(reserve,reservationProof),Reserve(competing,
                reservationProof with {CommandId=competing.CommandId}));
            Assert.Single(attempts,x=>x.Code=="reserved");
            Assert.Single(attempts,x=>x.Code=="funding_capacity_exceeded");
            await using(var reader=Db())
            {
                var view=Assert.IsType<PublicContributionOptions>(Assert.IsAssignableFrom<IValueHttpResult>(
                    await PublicContributionEndpoints.ReadAsync(project.Id,new DefaultHttpContext(),reader,default)).Value);
                Assert.False(view.CanInitiate);Assert.Equal("recorded_capacity_insufficient",view.Status);
                Assert.Equal("99999",view.RecordedRemainingRial);
                Assert.DoesNotContain(guest.Mobile,JsonSerializer.Serialize(view));
            }
            async Task<DirectFundingClosureResult> Close(bool complete=true,bool expired=false)
            {
                await using var writer=Db();
                return await new DirectFundingClosure(writer,new ClosureFixture(FundingCalendar.ClosesAtUtc(published),complete),
                    expired?new FixedClock(FundingCalendar.ClosesAtUtc(published).AddMinutes(1)):null).CloseAsync(project.Id);
            }
            Assert.Equal("pending_payment_unresolved",(await Close()).Code);
            var pending=await db.DirectContributionReservations.AsNoTracking().SingleAsync();
            var resolve=new ResolveContributionReservationCommand(Guid.NewGuid(),pending.Id,association.RegisteredOrganizationId,null);
            var resolution=new VerifiedReservationResolution(resolve.CommandId,pending.Id,null,officer.ExternalSubject,
                "fixture-bank-final",false);
            async Task<DirectReservationResult> Resolve(ResolveContributionReservationCommand input,VerifiedReservationResolution? evidence)
            {
                await using var writer=Db();
                var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),
                    new Claim("roles",SystemRoles.Supervisor)],"fixture"));
                return await new DirectContributionReservationCommands(writer,new ReservationFixture(null,evidence))
                    .ResolveAsync(caller,input);
            }
            Assert.Equal("payment_outcome_unresolved",(await Resolve(resolve,resolution)).Code);
            using(var resolver=new ServiceCollection().AddSingleton<IContributionReservationAdmission>(
                new ReservationFixture(null,resolution with {NoPaymentConclusivelyEstablished=true})).BuildServiceProvider())
            await using(var writer=Db())
            {
                var ctx=new DefaultHttpContext{RequestServices=resolver};
                var before=await OrganizationReceiptEndpoints.PendingAsync(association.RegisteredOrganizationId,1,receiptCaller,ctx,writer,default);
                Assert.Equal(pending.Id,Assert.Single(Assert.IsType<OrganizationPendingReservationPage>(
                    Assert.IsAssignableFrom<IValueHttpResult>(before).Value).Items).ReservationId);
                var denied=await OrganizationReceiptEndpoints.ResolveAsync(association.RegisteredOrganizationId,pending.Id,
                    new(null,resolve.CommandId),principalCaller,ctx,writer,default);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(denied);
                var blocked=await OrganizationReceiptEndpoints.ResolveAsync(association.RegisteredOrganizationId,pending.Id,
                    new(null,resolve.CommandId),receiptCaller,new DefaultHttpContext{RequestServices=noReceiptSource},writer,default);
                Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(blocked).StatusCode);
                var response=await OrganizationReceiptEndpoints.ResolveAsync(association.RegisteredOrganizationId,pending.Id,
                    new(null,resolve.CommandId),receiptCaller,ctx,writer,default);
                Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode);
                var after=await OrganizationReceiptEndpoints.PendingAsync(association.RegisteredOrganizationId,1,receiptCaller,ctx,writer,default);
                Assert.Empty(Assert.IsType<OrganizationPendingReservationPage>(Assert.IsAssignableFrom<IValueHttpResult>(after).Value).Items);
            }
            Assert.Equal("reservation_already_resolved",(await Resolve(resolve,resolution with {NoPaymentConclusivelyEstablished=true})).Code);
            var nextReserve=reserve with {CommandId=Guid.NewGuid()};
            Assert.Equal("contribution_evidence_unverified",(await Reserve(nextReserve,reservationProof with
                {CommandId=nextReserve.CommandId,FundingClosesAtUtc=FundingCalendar.ClosesAtUtc(published).AddMinutes(1)})).Code);
            Assert.Equal("reserved",(await Reserve(nextReserve,reservationProof with {CommandId=nextReserve.CommandId})).Code);
            var pending2=await db.DirectContributionReservations.AsNoTracking().SingleAsync(x=>x.Id==nextReserve.CommandId);
            var matchCommand=receiptCommand with {CommandId=Guid.NewGuid(),EvidenceId=Guid.NewGuid()};
            var matchProof=receiptProof with {EvidenceId=matchCommand.EvidenceId,AmountRial=pending2.AmountRial,
                ReceivedAtUtc=DateTimeOffset.UtcNow,TransactionFingerprint=new string('b',64)};
            Assert.Equal("individual_reservation_contact_mismatch",(await Record(matchCommand,
                matchProof with {IndividualReservationId=Guid.NewGuid()})).Code);
            Assert.Equal("individual_reservation_contact_mismatch",(await Record(matchCommand,
                matchProof with {IndividualReservationId=pending2.Id,IndividualContact=guest with {Mobile="09100000000"}})).Code);
            var matched=await Record(matchCommand,matchProof with {IndividualReservationId=pending2.Id,
                PaymentSms=new PaymentConfirmationEvidence("9876543210",guest.Mobile)});
            Assert.Equal("recorded",matched.Code);
            await using(var reader=Db())
            {
                var notice=await reader.OutboxMessages.AsNoTracking().SingleAsync(x=>x.EventType==PaymentConfirmationSmsNotice.EventType);
                Assert.Equal("direct_receipt",notice.AggregateType);
                Assert.Equal(matched.ReceiptId!.Value.ToString("D"),notice.AggregateId);
                Assert.Equal("{}",notice.PayloadJson);
                Assert.DoesNotContain(guest.Mobile,JsonSerializer.Serialize(notice));
                Assert.DoesNotContain("9876543210",JsonSerializer.Serialize(notice));
            }
            var smsFake=new ConfirmationSmsFixture();
            var smsServices=new ServiceCollection();
            smsServices.AddDbContext<MoonDbContext>(options=>options.UseNpgsql(_testConnection));
            smsServices.AddSingleton<Moon.Platform.Api.Integrations.Sms.ISmsProvider>(smsFake);
            await using(var serviceProvider=smsServices.BuildServiceProvider())
            {
                var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                {
                    ["ExternalServices:Sms:Provider"]="SmsIr",["ExternalServices:Sms:ApiKey"]="fixture-only",
                    ["ExternalServices:Sms:PaymentConfirmationEnabled"]="true",
                    ["ExternalServices:Sms:PaymentConfirmationTemplateId"]="341233"
                }).Build();
                var dispatcher=new DirectPaymentSmsDispatcher(serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                    configuration,NullLogger<DirectPaymentSmsDispatcher>.Instance);
                Assert.True(await dispatcher.DispatchOneAsync(default));
                Assert.False(await dispatcher.DispatchOneAsync(default));
                Assert.Equal(1,smsFake.Calls);
                Assert.Equal(guest.Mobile,smsFake.Mobile);
                Assert.Equal("9876543210",smsFake.Tokens!["Reference"]);
                Assert.Equal((pending2.AmountRial/10m).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture),smsFake.Tokens["Amount"]);
                Assert.Equal(3,smsFake.Tokens.Count);
            }
            await using(var reader=Db())
            {
                await using var tx=await reader.Database.BeginTransactionAsync();
                Assert.Equal(guest.Mobile,await IndividualReceiptContact.ResolveAsync(reader,project.Id,guest.ContributorRef));
            }
            Assert.DoesNotContain(guest.Mobile,JsonSerializer.Serialize(await db.AuditEvents.AsNoTracking().ToListAsync()));
            var link=new ResolveContributionReservationCommand(Guid.NewGuid(),pending2.Id,association.RegisteredOrganizationId,matched.ReceiptId);
            var linkProof=new VerifiedReservationResolution(link.CommandId,pending2.Id,matched.ReceiptId,
                officer.ExternalSubject,"fixture-match",false);
            Assert.Equal("resolved",(await Resolve(link,linkProof)).Code);
            Assert.Equal(2,await db.DirectReservationResolutions.CountAsync());
            var final=reserve with {CommandId=Guid.NewGuid()};
            Assert.Equal("funding_capacity_exceeded",(await Reserve(final,reservationProof with {CommandId=final.CommandId})).Code);
            Assert.Equal("closure_evidence_unverified",(await Close(false)).Code);
            Assert.Equal("funding_window_open",(await Close()).Code);
            var finalReceipt=receiptCommand with {CommandId=Guid.NewGuid(),EvidenceId=Guid.NewGuid()};
            var finalProof=receiptProof with {EvidenceId=finalReceipt.EvidenceId,AmountRial=shortfall?9:99999,
                ReceivedAtUtc=DateTimeOffset.UtcNow,TransactionFingerprint=new string('c',64)};
            Assert.Equal("recorded",(await Record(finalReceipt,finalProof)).Code);
            var closures=await Task.WhenAll(Close(expired:shortfall),Close(expired:shortfall));
            var closed=Assert.Single(closures,x=>x.Code=="closed");
            Assert.Single(closures,x=>x.Code=="already_closed");
            Assert.Equal(shortfall?DirectFundingClosure.Shortfall:DirectFundingClosure.Full,closed.Closure!.Outcome);
            Assert.Equal(shortfall?200010L:300000L,closed.Closure.ReceivedRial);
            Assert.Equal("funding_closed",(await Reserve(final,reservationProof with {CommandId=final.CommandId})).Code);
            var startCmd=new ProjectStartAuthorizationCommand(project.Id,version.Id,digest,association.AssociationId,
                new DateOnly(2028,1,1),Guid.NewGuid());
            var startProof=new ProjectStartProof(reviewer.ExternalSubject,"fixture-only-start",version.Id,digest,
                association.AssociationId,association.RegisteredOrganizationId,
                new ExecutionStartFacts(300000,300000,true,true,true,true,false,false,true,true,true),[new(1,1,30)],closed.AuditId);
            if(shortfall)
            {
                var startup=new AppUser{ExternalSubject="fixture-startup"};
                db.Users.Add(startup);
                db.Memberships.Add(new Membership{UserId=startup.Id,OrganizationId=owner.Id,RoleId=SystemRoles.StartupId});
                await db.SaveChangesAsync();
                var startupCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",startup.ExternalSubject),
                    new Claim("roles",SystemRoles.Startup)],"fixture"));
                var legacyRevisedJson=json.Replace("30000","20001",StringComparison.Ordinal);
                var revisedPlan=System.Text.Json.Nodes.JsonNode.Parse(legacyRevisedJson)!.AsObject();
                revisedPlan["planSchemaVersion"]=2;
                revisedPlan["steps"]!["2"]![CompleteProjectPlan.StageEvidenceField]=
                    new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonValue.Create("Fixture stage evidence"));
                var revisedJson=revisedPlan.ToJsonString();
                var submit=new SubmitShortfallPlan(project.Id,closed.AuditId!.Value,0,Guid.NewGuid(),
                    "Revised fixture","Reduced scope",revisedJson);
                async Task<ShortfallPlanState> Submit(ClaimsPrincipal who,SubmitShortfallPlan cmd)
                {
                    await using var writer=Db();
                    return await new ShortfallRedesignCommands(writer).SubmitAsync(who,cmd);
                }
                async Task<ShortfallPlanState> Review(ClaimsPrincipal who,ReviewShortfallPlan cmd)
                {
                    await using var writer=Db();
                    return await new ShortfallRedesignCommands(writer).ReviewAsync(who,cmd);
                }
                Assert.Equal("startup_authority_required",(await Submit(principalCaller,submit)).Code);
                Assert.Equal("redesign_plan_incomplete_or_budget_mismatch",(await Submit(startupCaller,submit with {ProposalJson=json})).Code);
                // Correct budget alone is not enough for a new redesign: v1 remains historical only.
                Assert.Equal("redesign_plan_incomplete_or_budget_mismatch",(await Submit(startupCaller,
                    submit with {ProposalJson=legacyRevisedJson})).Code);
                Assert.Single(await db.ProjectVersions.AsNoTracking().ToListAsync());
                Assert.False(await db.AuditEvents.AnyAsync(x=>x.Action==ShortfallRedesignCommands.Action));
                await using(var writer=Db())
                {
                    var denied=await ShortfallPlanEndpoints.ReadStartupAsync(project.Id,principalCaller,new DefaultHttpContext(),writer,default);
                    Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(denied);
                    var initial=await ShortfallPlanEndpoints.ReadStartupAsync(project.Id,startupCaller,new DefaultHttpContext(),writer,default);
                    var view=Assert.IsType<ShortfallPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(initial).Value);
                    Assert.True(view.CanSubmit);Assert.Equal("200010",view.BudgetRial);
                    using var proposal=JsonDocument.Parse(revisedJson);
                    var response=await ShortfallPlanEndpoints.SubmitAsync(project.Id,
                        new(submit.ClosureAuditId,submit.ExpectedRevision,submit.CommandId,submit.Title,submit.Description,proposal.RootElement),
                        startupCaller,new DefaultHttpContext(),writer,default);
                    Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode);
                }
                ShortfallPlanState proposed;
                await using(var reader=Db())
                {
                    await using var transaction=await reader.Database.BeginTransactionAsync();
                    proposed=await ShortfallRedesignCommands.ReadAsync(reader,project.Id);
                }
                Assert.Equal("ok",proposed.Code);
                var first=proposed.Last!;
                var review=new ReviewShortfallPlan(project.Id,submit.ClosureAuditId,first.VersionId,first.PlanDigest,
                    proposed.Revision,Guid.NewGuid(),false,"Revise scope");
                Assert.Equal("aineh_authority_required",(await Review(startupCaller,review)).Code);
                Assert.Equal("redesign_baseline_changed",(await Review(principalCaller,review with {PlanDigest=new string('0',64)})).Code);
                int rejectedRevision;
                await using(var writer=Db())
                {
                    var read=await ShortfallPlanEndpoints.ReadAinehAsync(project.Id,principalCaller,new DefaultHttpContext(),writer,default);
                    var view=Assert.IsType<ShortfallPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(read).Value);
                    Assert.True(view.CanReview);Assert.Equal(first.PlanDigest,view.Plan.PlanDigest);
                    var response=await ShortfallPlanEndpoints.ReviewAsync(project.Id,
                        new(review.ClosureAuditId,review.VersionId,review.PlanDigest,review.ExpectedRevision,review.CommandId,false,review.Reason),
                        principalCaller,new DefaultHttpContext(),writer,default);
                    Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode);
                    var after=await ShortfallPlanEndpoints.ReadStartupAsync(project.Id,startupCaller,new DefaultHttpContext(),writer,default);
                    var next=Assert.IsType<ShortfallPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(after).Value);
                    Assert.True(next.CanSubmit);Assert.Equal("Revise scope",next.RejectionReason);
                    rejectedRevision=next.Revision;
                }
                var resubmitted=await Submit(startupCaller,submit with {ExpectedRevision=rejectedRevision,CommandId=Guid.NewGuid()});
                Assert.Equal("applied",resubmitted.Code);
                var secondPlan=resubmitted.Last!;
                var accepted=await Review(principalCaller,review with {VersionId=secondPlan.VersionId,PlanDigest=secondPlan.PlanDigest,
                    ExpectedRevision=resubmitted.Revision,CommandId=Guid.NewGuid(),Approve=true,Reason=null});
                Assert.Equal("applied",accepted.Code);
                Assert.Equal(ShortfallRedesignCommands.Approved,accepted.Last!.Kind);
                Assert.Equal(1,(await db.Projects.AsNoTracking().SingleAsync()).CurrentVersionNumber);
                Assert.Equal(association.AssociationId,(await db.ProjectReceivingOrganizations.AsNoTracking().SingleAsync()).AssociationId);
                Assert.Equal(3,await db.ProjectVersions.CountAsync());
                startCmd=startCmd with {ExpectedVersionId=secondPlan.VersionId,ExpectedPlanDigest=secondPlan.PlanDigest};
                startProof=startProof with {VersionId=secondPlan.VersionId,PlanDigest=secondPlan.PlanDigest,
                    Funding=new ExecutionStartFacts(200010,200010,true,true,true,true,true,true,true,true,true)};
            }
            async Task<ProjectStartAuthorizationResult> Start(ProjectStartProof proof)
            {
                await using var writer=Db();
                return await new ProjectStartAuthorizationCommands(writer,new StartFixture(proof))
                    .ExecuteAsync(principalCaller,startCmd);
            }
            Assert.Equal("approved_relative_stages_changed",(await Start(startProof with {ApprovedRelativeStages=[new(1,1,31)]})).Code);
            Assert.Equal("funding_closure_unverified",(await Start(startProof with {FundingClosureAuditId=Guid.NewGuid()})).Code);
            using (var startPanelServices = new ServiceCollection().AddSingleton<IProjectStartAdmission, RecordedFundingStartAdmission>()
                .BuildServiceProvider())
            using (var noStartEvidence = new ServiceCollection().BuildServiceProvider())
            await using (var writer = Db())
            {
                var context = new DefaultHttpContext { RequestServices = startPanelServices };
                var fromPanel = new StartProjectFromPanel(startCmd.ExpectedVersionId, startCmd.ExpectedPlanDigest,
                    startCmd.ExpectedAssociationId, startCmd.OfficialStartDate, startCmd.CommandId);
                var blocked = await ProjectLifecyclePanelEndpoints.StartAsync(project.Id, fromPanel, principalCaller,
                    new DefaultHttpContext { RequestServices = noStartEvidence }, writer, default);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsAssignableFrom<IStatusCodeHttpResult>(blocked).StatusCode);
                var before = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller, context, writer, default);
                Assert.True(Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(before).Value)
                    .ExecutionActions?.CanStart == true);
                var startResponse = await ProjectLifecyclePanelEndpoints.StartAsync(project.Id, fromPanel, principalCaller,
                    context, writer, default);
                Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(startResponse).StatusCode);
            }
            var startAudit = await db.AuditEvents.AsNoTracking().SingleAsync(x => x.Action == "execution.start.authorized");
            var started = new ProjectStartAuthorizationResult("applied", startAudit.Id);
            var paymentIdentity=new ExecutionPaymentIdentity(project.Id,startCmd.ExpectedVersionId,startCmd.ExpectedPlanDigest,
                association.AssociationId,association.RegisteredOrganizationId,started.AuthorizationAuditId!.Value);
            var advance=new AuthorizeAdvanceCommand(paymentIdentity,Guid.NewGuid(),null,50000,Guid.NewGuid());
            var advanceProof=new VerifiedAdvanceTerms(advance.CommandId,paymentIdentity,advance.TermId,null,50000,50000,
                new string('e',64),"fixture-exact-advance-terms",true);
            var officerCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",officer.ExternalSubject),
                new Claim("roles",SystemRoles.Supervisor)],"fixture"));
            async Task<ExecutionPaymentResult> Authorize(ClaimsPrincipal who,AuthorizeAdvanceCommand input,VerifiedAdvanceTerms? evidence)
            {
                await using var writer=Db();
                return await new DirectExecutionPayments(writer,new PaymentFixture(evidence,null)).AuthorizeAdvanceAsync(who,input);
            }
            Assert.Equal("aineh_authority_required",(await Authorize(officerCaller,advance,advanceProof)).Code);
            Assert.Equal("advance_terms_unverified",(await Authorize(principalCaller,advance,advanceProof with {ConditionsFulfilled=false})).Code);
            var another=advance with {CommandId=Guid.NewGuid()};
            var advanceResults=await Task.WhenAll(Authorize(principalCaller,advance,advanceProof),
                Authorize(principalCaller,another,advanceProof with {CommandId=another.CommandId}));
            var authorized=Assert.Single(advanceResults,x=>x.Code=="authorized");
            Assert.Single(advanceResults,x=>x.Code=="advance_capacity_exceeded");
            var pay=new RecordExecutionPaymentCommand(paymentIdentity,authorized.AuditId,null,Guid.NewGuid(),Guid.NewGuid());
            var payProof=new VerifiedExecutionPayment(pay.CommandId,pay.EvidenceId,paymentIdentity,pay.AdvanceAuditId,null,
                owner.Id,50000,0,bankAccount,verified.Id,DateTimeOffset.UtcNow,new string('e',64),"fixture-bank-payout",
                "fixture-reconciled",officer.ExternalSubject);
            async Task<ExecutionPaymentResult> Pay(ClaimsPrincipal who,RecordExecutionPaymentCommand input,VerifiedExecutionPayment? evidence)
            {
                await using var writer=Db();
                return await new DirectExecutionPayments(writer,new PaymentFixture(null,evidence)).RecordAsync(who,input);
            }
            Assert.Equal("payout_authority_required",(await Pay(principalCaller,pay,payProof)).Code);
            Assert.Equal("payment_evidence_unverified",(await Pay(officerCaller,pay,payProof with {StartupOrganizationId=recipient.Id})).Code);
            Assert.Equal("advance_payment_capacity_exceeded",(await Pay(officerCaller,pay,payProof with {AmountRial=50001})).Code);
            Assert.Equal("recorded",(await Pay(officerCaller,pay,payProof)).Code);
            var stagePay=new RecordExecutionPaymentCommand(paymentIdentity,null,1,Guid.NewGuid(),Guid.NewGuid());
            var stageProof=payProof with {CommandId=stagePay.CommandId,EvidenceId=stagePay.EvidenceId,
                AdvanceAuditId=null,StageSequence=1,AmountRial=(shortfall?200010:300000)-50000,StageOffsetRial=50000,
                TransactionFingerprint=new string('f',64),PaidAtUtc=DateTimeOffset.UtcNow};
            Assert.Equal("stage_performance_approval_required",(await Pay(officerCaller,stagePay,stageProof)).Code);
            if(!shortfall)
            {
                var startup=new AppUser{ExternalSubject="fixture-startup"};
                db.Users.Add(startup);
                db.Memberships.Add(new Membership{UserId=startup.Id,OrganizationId=owner.Id,RoleId=SystemRoles.StartupId});
                await db.SaveChangesAsync();
            }
            var authorCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub","fixture-startup"),
                new Claim("roles",SystemRoles.Startup)],"fixture"));
            var report=new RecordReportCommand(new ReportIdentity(project.Id,paymentIdentity.VersionId,paymentIdentity.PlanDigest,1),
                ApprovedReportingBoundary.Submitted,Guid.NewGuid(),new string('1',64),0,Guid.NewGuid());
            async Task<RecordedReportResult> Report(ClaimsPrincipal who,RecordReportCommand input,VerifiedReportProof evidence)
            {
                await using var writer=Db();
                return await new RecordedReportCommands(writer,new ReportFixture(evidence)).ExecuteAsync(who,input);
            }
            using (var noReportEvidence = new ServiceCollection().BuildServiceProvider())
            using (var uploadEvidence = new ServiceCollection().AddSingleton<IRecordedReportAdmission>(new ReportFixture(
                new VerifiedReportProof("fixture-startup", "fixture-report", null, null, null))).BuildServiceProvider())
            using (var reviewEvidence = new ServiceCollection().AddSingleton<IRecordedReportAdmission>(new ReportFixture(
                new VerifiedReportProof(reviewer.ExternalSubject, "fixture-performance", new string('2',64),
                    new StagePerformanceFacts(true,true,true,true,true,false,true), null))).BuildServiceProvider())
            await using (var writer = Db())
            {
                var submit = new ProjectReportSubmission(paymentIdentity.VersionId, paymentIdentity.PlanDigest, 1,
                    report.ReportId, report.ReportDigest, 0, report.CommandId);
                var unavailable = await ProjectLifecyclePanelEndpoints.SubmitReportAsync(project.Id, submit, authorCaller,
                    new DefaultHttpContext { RequestServices = noReportEvidence }, writer, default);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsAssignableFrom<IStatusCodeHttpResult>(unavailable).StatusCode);

                var uploadContext = new DefaultHttpContext { RequestServices = uploadEvidence };
                var owningView = await ProjectLifecyclePanelEndpoints.ReadStartupAsync(project.Id, authorCaller, uploadContext, writer, default);
                Assert.Contains(Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(owningView).Value).Reports,
                    item => item.Stage == 1 && item.CanSubmit);
                var stageSubmissionResponse = await ProjectLifecyclePanelEndpoints.SubmitReportAsync(project.Id, submit, authorCaller,
                    uploadContext, writer, default);
                Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stageSubmissionResponse).StatusCode);

                var reviewContext = new DefaultHttpContext { RequestServices = reviewEvidence };
                var reviewerView = await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, principalCaller, reviewContext, writer, default);
                Assert.Contains(Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(reviewerView).Value).Reports,
                    item => item.Stage == 1 && item.CanApprove && item.Revision == 1);
                var review = new ProjectReportReview(paymentIdentity.VersionId, paymentIdentity.PlanDigest, 1,
                    report.ReportId, report.ReportDigest, 1, Guid.NewGuid(), true, null);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await ProjectLifecyclePanelEndpoints.ReviewReportAsync(
                    project.Id, review, authorCaller, reviewContext, writer, default));
                var approved = await ProjectLifecyclePanelEndpoints.ReviewReportAsync(project.Id, review, principalCaller,
                    reviewContext, writer, default);
                Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(approved).StatusCode);
            }
            stageProof=stageProof with {PaidAtUtc=DateTimeOffset.UtcNow};
            Assert.Equal("stage_payment_capacity_exceeded",(await Pay(officerCaller,stagePay,stageProof with {AmountRial=stageProof.AmountRial+1})).Code);
            Assert.Equal("bank_transaction_already_recorded",(await Pay(officerCaller,stagePay,stageProof with
                {TransactionFingerprint=receipt.TransactionFingerprint})).Code);
            Assert.Equal("recorded",(await Pay(officerCaller,stagePay,stageProof)).Code);
            Assert.Equal(2,await db.AuditEvents.CountAsync(x=>x.Action==DirectExecutionPayments.PaymentAction));
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action==DirectExecutionPayments.AdvanceAction));
            Assert.Empty(await db.Set<ExecutionDisbursement>().ToListAsync());
            Assert.Empty(await db.LedgerJournals.ToListAsync());
            Assert.Equal("start_or_stop_already_recorded",(await Start(startProof)).Code);
            var settlement=new RecordSettlementReportCommand(paymentIdentity,Guid.NewGuid(),new string('3',64),Guid.NewGuid());
            async Task<DirectSettlementResult> Settle(ClaimsPrincipal who,RecordSettlementReportCommand input,bool complete=true)
            {
                await using var writer=Db();
                return await new DirectFinancialSettlement(writer,new SettlementFixture(complete,false)).RecordAsync(who,input);
            }
            Assert.Equal("settlement_history_unresolved",(await Settle(officerCaller,settlement)).Code);
            var finalReport=report with {Identity=report.Identity with {StageSequence=null},ReportId=Guid.NewGuid(),
                ReportDigest=new string('4',64),CommandId=Guid.NewGuid()};
            Assert.Equal("applied",(await Report(authorCaller,finalReport,new VerifiedReportProof("fixture-startup","fixture-final",null,null,null))).Code);
            var finalReview=finalReport with {Kind=ApprovedReportingBoundary.Approved,ExpectedRevision=1,CommandId=Guid.NewGuid()};
            Assert.Equal("applied",(await Report(principalCaller,finalReview,new VerifiedReportProof(reviewer.ExternalSubject,
                "fixture-final-review",new string('5',64),null,new FinalReportFacts([1],[1],true,true,true,true,true,true,true,true,true,true,false)))).Code);
            Assert.Equal("organization_settlement_authority_required",(await Settle(principalCaller,settlement)).Code);
            Assert.Equal("financial_obligations_unresolved",(await Settle(officerCaller,settlement,false)).Code);
            var settled=await Settle(officerCaller,settlement);
            Assert.Equal("reported",settled.Code);
            var moonReviewer=new AppUser{ExternalSubject="fixture-moon-settlement"};
            db.Users.Add(moonReviewer);await db.SaveChangesAsync();
            await PrincipalAcceptanceFixture.AcceptAsync(db,"moon",null,moonReviewer);
            var moonCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",moonReviewer.ExternalSubject),
                new Claim("roles",SystemRoles.SystemAdmin)],"fixture"));
            var check=new VerifySettlementReportCommand(paymentIdentity,settled.AuditId!.Value,Guid.NewGuid());
            async Task<DirectSettlementResult> VerifySettlement(ClaimsPrincipal who,VerifySettlementReportCommand input,bool verified=true)
            {
                await using var writer=Db();
                return await new DirectFinancialSettlement(writer,new SettlementFixture(true,verified)).VerifyAsync(who,input);
            }
            Assert.Equal("moon_settlement_authority_required",(await VerifySettlement(officerCaller,check)).Code);
            Assert.Equal("settlement_report_changed",(await VerifySettlement(moonCaller,check with {ReportAuditId=Guid.NewGuid()})).Code);
            Assert.Equal("moon_settlement_verification_required",(await VerifySettlement(moonCaller,check,false)).Code);
            Assert.Equal("verified",(await VerifySettlement(moonCaller,check)).Code);
            await using(var writer=Db())
            {
                await using var tx=await writer.Database.BeginTransactionAsync();
                Assert.Equal("verified",(await DirectFinancialSettlement.ReadCurrentAsync(writer,paymentIdentity)).Code);
            }
            var lateCommand=receiptCommand with {CommandId=Guid.NewGuid(),EvidenceId=Guid.NewGuid()};
            Assert.Equal("recorded",(await Record(lateCommand,receiptProof with {EvidenceId=lateCommand.EvidenceId,
                AmountRial=1,ReceivedAtUtc=DateTimeOffset.UtcNow,TransactionFingerprint=new string('d',64)})).Code);
            await using(var writer=Db())
            {
                await using var tx=await writer.Database.BeginTransactionAsync();
                Assert.Equal("closure_history_stale",(await DirectFundingClosure.ReadCurrentAsync(writer,project.Id)).Code);
                Assert.Equal("settlement_history_stale",(await DirectFinancialSettlement.ReadCurrentAsync(writer,paymentIdentity)).Code);
            }
            var target=new CorrectionTarget(project.Id,association.RegisteredOrganizationId,DirectFinancialCorrection.Receipt,receipt.Id);
            var requestCorrection=new RequestFinancialCorrection(target,receipt.AmountRial,100000,"Bank statement correction",Guid.NewGuid(),Guid.NewGuid());
            async Task<FinancialCorrectionResult> RequestCorrection(ClaimsPrincipal who,RequestFinancialCorrection input,bool evidence=true)
            {
                await using var writer=Db();
                return await new DirectFinancialCorrection(writer,new CorrectionFixture(evidence)).RequestAsync(who,input);
            }
            Assert.Equal("organization_correction_authority_required",(await RequestCorrection(moonCaller,requestCorrection)).Code);
            Assert.Equal("correction_baseline_changed",(await RequestCorrection(officerCaller,requestCorrection with {ExpectedAmountRial=99})).Code);
            Assert.Equal("correction_evidence_unverified",(await RequestCorrection(officerCaller,requestCorrection,false)).Code);
            var panelInput=new SubmitPanelCorrection(project.Id,DirectFinancialCorrection.Receipt,receipt.Id,"100001","100000",
                requestCorrection.Reason,requestCorrection.EvidenceId,requestCorrection.CommandId);
            using var absentCorrectionServices=new ServiceCollection().BuildServiceProvider();
            using var correctionServices=new ServiceCollection().AddSingleton<IDirectCorrectionAdmission>(new CorrectionFixture(true)).BuildServiceProvider();
            await using var correctionWriter=Db();
            var missingEvidence=await FinancialCorrectionPanelEndpoints.SubmitAsync(association.RegisteredOrganizationId,panelInput,officerCaller,
                new DefaultHttpContext{RequestServices=absentCorrectionServices},correctionWriter,default);
            Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(missingEvidence).StatusCode);
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await FinancialCorrectionPanelEndpoints.SubmitAsync(
                Guid.NewGuid(),panelInput,officerCaller,new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default));
            var badAmount=await FinancialCorrectionPanelEndpoints.SubmitAsync(association.RegisteredOrganizationId,
                panelInput with {CorrectedAmountRial="100000.5"},officerCaller,new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default);
            Assert.Equal(400,Assert.IsAssignableFrom<IStatusCodeHttpResult>(badAmount).StatusCode);
            var submittedCorrection=await FinancialCorrectionPanelEndpoints.SubmitAsync(association.RegisteredOrganizationId,panelInput,officerCaller,
                new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default);
            var correction=Assert.IsType<FinancialCorrectionResult>(Assert.IsAssignableFrom<IValueHttpResult>(submittedCorrection).Value);
            Assert.Equal("requested",correction.Code);
            Assert.Equal("correction_already_recorded",(await RequestCorrection(officerCaller,requestCorrection)).Code);
            async Task<FinancialCorrectionProjectionResult> ProjectCorrection(Guid organizationId)
            {
                await using var writer = Db();
                return await new DirectFinancialCorrectionProjection(writer).ReadAsync(project.Id, organizationId);
            }
            Assert.Equal("correction_approval_pending", (await ProjectCorrection(association.RegisteredOrganizationId)).Code);
            await using(var financeWriter=Db())
            {
                var pendingFinance=await AdminProjectFinanceEndpoints.ReadAsync(project.Id,moonCaller,new DefaultHttpContext(),financeWriter,default);
                var pendingView=Assert.IsType<AdminProjectFinanceView>(Assert.IsAssignableFrom<IValueHttpResult>(pendingFinance).Value);
                Assert.Equal("correction_pending",pendingView.Status);
                Assert.Null(pendingView.CorrectedReceiptsRial);
                Assert.Null(pendingView.OriginalPayoutsRial);
            }
            Assert.Equal("correction_projection_scope_changed", (await ProjectCorrection(Guid.NewGuid())).Code);
            var approveCorrection=new ApproveFinancialCorrection(target,correction.AuditId!.Value,Guid.NewGuid());
            async Task<FinancialCorrectionResult> ApproveCorrection(ClaimsPrincipal who,ApproveFinancialCorrection input,bool evidence=true)
            {
                await using var writer=Db();
                return await new DirectFinancialCorrection(writer,new CorrectionFixture(evidence)).ApproveAsync(who,input);
            }
            Assert.Equal("moon_correction_authority_required",(await ApproveCorrection(officerCaller,approveCorrection)).Code);
            Assert.Equal("correction_request_changed",(await ApproveCorrection(moonCaller,approveCorrection with {RequestAuditId=Guid.NewGuid()})).Code);
            Assert.Equal("correction_evidence_unverified",(await ApproveCorrection(moonCaller,approveCorrection,false)).Code);
            var pendingPanel=await FinancialCorrectionPanelEndpoints.MoonAsync(project.Id,1,moonCaller,
                new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default);
            var pendingCorrection=Assert.Single(Assert.IsType<CorrectionPanelPage>(Assert.IsAssignableFrom<IValueHttpResult>(pendingPanel).Value).Items);
            Assert.Equal("pending",pendingCorrection.Status);
            Assert.True(pendingCorrection.CanApprove);
            Assert.Equal("100001",pendingCorrection.OriginalAmountRial);
            Assert.Equal("100000",pendingCorrection.CorrectedAmountRial);
            var disabledPanel=await FinancialCorrectionPanelEndpoints.MoonAsync(project.Id,1,moonCaller,
                new DefaultHttpContext{RequestServices=absentCorrectionServices},correctionWriter,default);
            Assert.False(Assert.Single(Assert.IsType<CorrectionPanelPage>(Assert.IsAssignableFrom<IValueHttpResult>(disabledPanel).Value).Items).CanApprove);
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await FinancialCorrectionPanelEndpoints.MoonAsync(project.Id,1,
                officerCaller,new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default));
            var confirmation=new ConfirmPanelCorrection(approveCorrection.RequestAuditId,approveCorrection.CommandId);
            var noApprovalEvidence=await FinancialCorrectionPanelEndpoints.ConfirmAsync(project.Id,confirmation,moonCaller,
                new DefaultHttpContext{RequestServices=absentCorrectionServices},correctionWriter,default);
            Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(noApprovalEvidence).StatusCode);
            var approvedResponse=await FinancialCorrectionPanelEndpoints.ConfirmAsync(project.Id,confirmation,moonCaller,
                new DefaultHttpContext{RequestServices=correctionServices},correctionWriter,default);
            var approvedCorrection=Assert.IsType<FinancialCorrectionResult>(Assert.IsAssignableFrom<IValueHttpResult>(approvedResponse).Value);
            var organizationCorrections=await FinancialCorrectionPanelEndpoints.OrganizationAsync(association.RegisteredOrganizationId,1,officerCaller,
                new DefaultHttpContext(),correctionWriter,default);
            var approvedPanel=Assert.Single(Assert.IsType<CorrectionPanelPage>(Assert.IsAssignableFrom<IValueHttpResult>(organizationCorrections).Value).Items);
            Assert.Equal("approved",approvedPanel.Status);
            Assert.False(approvedPanel.CanApprove);
            Assert.Equal("approved", approvedCorrection.Code);
            var projection = await ProjectCorrection(association.RegisteredOrganizationId);
            Assert.Equal("projected", projection.Code);
            var amounts = Assert.IsType<CorrectedProjectAmounts>(projection.Amounts);
            var appliedCorrection = Assert.Single(amounts.Corrections);
            Assert.Equal(correction.AuditId!.Value, appliedCorrection.RequestAuditId);
            Assert.Equal(approvedCorrection.AuditId!.Value, appliedCorrection.ApprovalAuditId);
            Assert.Equal(100001L, appliedCorrection.Baseline.OriginalAmountRial);
            Assert.Equal(100000L, appliedCorrection.CorrectedAmountRial);
            Assert.Equal(amounts.OriginalReceiptsRial - 1, amounts.CorrectedReceiptsRial);
            Assert.Equal(amounts.OriginalPayoutsRial, amounts.CorrectedPayoutsRial);
            Assert.Equal(amounts.CorrectedReceiptsRial - amounts.CorrectedPayoutsRial, amounts.CorrectedReceiptLessPayoutRial);
            Assert.Equal("correction_already_approved",(await ApproveCorrection(moonCaller,approveCorrection)).Code);
            var correctedReport = new RecordSettlementReportCommand(paymentIdentity, Guid.NewGuid(),
                new string('e', 64), Guid.NewGuid());
            async Task<DirectSettlementResult> RecordCorrectedSettlement(ClaimsPrincipal who, bool complete)
            {
                await using var writer = Db();
                return await new DirectCorrectedSettlement(writer, new SettlementFixture(complete, true))
                    .RecordAsync(who, correctedReport);
            }
            Assert.Equal("organization_settlement_authority_required", (await RecordCorrectedSettlement(moonCaller, true)).Code);
            Assert.Equal("financial_obligations_unresolved", (await RecordCorrectedSettlement(officerCaller, false)).Code);
            var submission = new SubmitCorrectedSettlement(correctedReport.ReportId, correctedReport.ReportDigest,
                correctedReport.CommandId);
            using var emptyServices = new ServiceCollection().BuildServiceProvider();
            using var verifiedServices = new ServiceCollection().AddSingleton<IDirectSettlementAdmission>(
                new SettlementFixture(true, true)).BuildServiceProvider();
            await using var panelWriter = Db();
            var withoutEvidence = await SettlementPanelEndpoints.SubmitAsync(association.RegisteredOrganizationId,
                project.Id, submission, officerCaller, new DefaultHttpContext { RequestServices = emptyServices }, panelWriter, default);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable,
                Assert.IsAssignableFrom<IStatusCodeHttpResult>(withoutEvidence).StatusCode);
            var submitted = await SettlementPanelEndpoints.SubmitAsync(association.RegisteredOrganizationId,
                project.Id, submission, officerCaller, new DefaultHttpContext { RequestServices = verifiedServices }, panelWriter, default);
            var correctedSettlement = Assert.IsType<DirectSettlementResult>(
                Assert.IsAssignableFrom<IValueHttpResult>(submitted).Value);
            Assert.Equal("reported", correctedSettlement.Code);
            Assert.Equal("settlement_report_already_recorded", (await RecordCorrectedSettlement(officerCaller, true)).Code);
            var correctedVerification = new VerifySettlementReportCommand(paymentIdentity, correctedSettlement.AuditId!.Value, Guid.NewGuid());
            async Task<DirectSettlementResult> VerifyCorrectedSettlement(ClaimsPrincipal who, bool verified)
            {
                await using var writer = Db();
                return await new DirectCorrectedSettlement(writer, new SettlementFixture(true, verified))
                    .VerifyAsync(who, correctedVerification);
            }
            Assert.Equal("moon_settlement_authority_required", (await VerifyCorrectedSettlement(officerCaller, true)).Code);
            Assert.Equal("moon_settlement_verification_required", (await VerifyCorrectedSettlement(moonCaller, false)).Code);
            var ready = await SettlementPanelEndpoints.MoonAsync(project.Id, moonCaller,
                new DefaultHttpContext { RequestServices = verifiedServices }, panelWriter, default);
            var approval = Assert.IsType<SettlementPanelStatus>(Assert.IsAssignableFrom<IValueHttpResult>(ready).Value);
            Assert.True(approval.CanVerify);
            Assert.Equal(correctedVerification.ReportAuditId, approval.ReportAuditId);
            var confirmed = await SettlementPanelEndpoints.ConfirmAsync(project.Id,
                new ConfirmCorrectedSettlement(correctedVerification.ReportAuditId, correctedVerification.CommandId),
                moonCaller, new DefaultHttpContext { RequestServices = verifiedServices }, panelWriter, default);
            Assert.Equal("verified", Assert.IsType<DirectSettlementResult>(
                Assert.IsAssignableFrom<IValueHttpResult>(confirmed).Value).Code);
            await using (var writer = Db())
            {
                await using var tx = await writer.Database.BeginTransactionAsync();
                Assert.Equal("verified", (await DirectCorrectedSettlement.ReadCurrentAsync(writer, paymentIdentity)).Code);
            }
            await using (var writer = Db())
            {
                var context = new DefaultHttpContext();
                var response = await SettlementPanelEndpoints.OrganizationAsync(association.RegisteredOrganizationId,
                    officerCaller, context, writer, default);
                var rows = Assert.IsType<List<SettlementPanelStatus>>(Assert.IsAssignableFrom<IValueHttpResult>(response).Value);
                Assert.Equal("corrected_verified", Assert.Single(rows).Status);
                Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await SettlementPanelEndpoints.OrganizationAsync(Guid.NewGuid(), officerCaller, new DefaultHttpContext(), writer, default));
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await SettlementPanelEndpoints.MoonAsync(project.Id, officerCaller, new DefaultHttpContext(), writer, default));

                var moon = await SettlementPanelEndpoints.MoonAsync(project.Id, moonCaller, new DefaultHttpContext(), writer, default);
                Assert.Equal("corrected_verified", Assert.IsType<SettlementPanelStatus>(
                    Assert.IsAssignableFrom<IValueHttpResult>(moon).Value).Status);
            }
            var payoutRow = await db.AuditEvents.AsNoTracking().FirstAsync(x => x.Action == DirectExecutionPayments.PaymentAction);
            var payoutRecord = JsonSerializer.Deserialize<RecordedExecutionPayment>(payoutRow.AfterJson!)!;
            var payoutTarget = new CorrectionTarget(project.Id, association.RegisteredOrganizationId,
                DirectFinancialCorrection.Payout, payoutRow.Id);
            var payoutRequest = new RequestFinancialCorrection(payoutTarget, payoutRecord.AmountRial,
                payoutRecord.AmountRial - 1, "Bank payout correction", Guid.NewGuid(), Guid.NewGuid());
            var recordedPayoutCorrection = await RequestCorrection(officerCaller, payoutRequest);
            Assert.Equal("requested", recordedPayoutCorrection.Code);
            Assert.Equal("correction_approval_pending", (await ProjectCorrection(association.RegisteredOrganizationId)).Code);
            Assert.Equal("approved", (await ApproveCorrection(moonCaller, new ApproveFinancialCorrection(payoutTarget,
                recordedPayoutCorrection.AuditId!.Value, Guid.NewGuid()))).Code);
            var combinedAmounts = Assert.IsType<CorrectedProjectAmounts>(
                (await ProjectCorrection(association.RegisteredOrganizationId)).Amounts);
            Assert.Equal(2, combinedAmounts.Corrections.Count);
            Assert.Equal(amounts.CorrectedReceiptsRial, combinedAmounts.CorrectedReceiptsRial);
            Assert.Equal(amounts.OriginalPayoutsRial - 1, combinedAmounts.CorrectedPayoutsRial);
            await using(var financeWriter=Db())
            {
                var http=new DefaultHttpContext();
                var finance=await AdminProjectFinanceEndpoints.ReadAsync(project.Id,moonCaller,http,financeWriter,default);
                var view=Assert.IsType<AdminProjectFinanceView>(Assert.IsAssignableFrom<IValueHttpResult>(finance).Value);
                Assert.Equal("recorded",view.Status);
                Assert.Equal(association.RegisteredOrganizationId,view.OrganizationId);
                Assert.Equal(combinedAmounts.OriginalReceiptsRial.ToString("0",System.Globalization.CultureInfo.InvariantCulture),view.OriginalReceiptsRial);
                Assert.Equal(combinedAmounts.CorrectedPayoutsRial.ToString("0",System.Globalization.CultureInfo.InvariantCulture),view.CorrectedPayoutsRial);
                Assert.Equal(2,view.ApprovedCorrectionCount);
                Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await AdminProjectFinanceEndpoints.ReadAsync(
                    project.Id,officerCaller,new DefaultHttpContext(),financeWriter,default));
            }
            await using (var writer = Db())
            {
                await using var tx = await writer.Database.BeginTransactionAsync();
                Assert.Equal("settlement_history_stale", (await DirectCorrectedSettlement.ReadCurrentAsync(writer, paymentIdentity)).Code);
            }
            Assert.Equal(100001L,(await db.DirectFundingReceipts.AsNoTracking().SingleAsync(x=>x.Id==receipt.Id)).AmountRial);
            Assert.True(await DirectFinancialCorrection.HasUnresolvedProjectionAsync(db,project.Id));
            Assert.Equal("financial_correction_unresolved",(await Reserve(final,reservationProof with {CommandId=final.CommandId})).Code);
            await using(var writer=Db())
            {
                await using var tx=await writer.Database.BeginTransactionAsync();
                Assert.Equal("financial_history_unverified",(await DirectFundingClosure.ReadCurrentAsync(writer,project.Id)).Code);
            }
            Assert.Equal(2,await db.AuditEvents.CountAsync(x=>x.Action==DirectFinancialCorrection.RequestAction));
            Assert.Equal(2,await db.AuditEvents.CountAsync(x=>x.Action==DirectFinancialCorrection.ApprovalAction));
            await using (var writer = Db())
            {
                var response = await OrganizationReceiptEndpoints.ListAsync(association.RegisteredOrganizationId, 1,
                    officerCaller, new DefaultHttpContext(), writer, default);
                var page = Assert.IsType<OrganizationReceiptPage>(Assert.IsAssignableFrom<IValueHttpResult>(response).Value);
                Assert.False(page.HasNextPage);
                var originalReceipt = Assert.Single(page.Items, item => item.ReceiptId == receipt.Id);
                Assert.Equal("100001", originalReceipt.AmountRial);
                Assert.Equal("approved", originalReceipt.CorrectionStatus);
                Assert.All(page.Items, item => Assert.Equal(project.Id, item.ProjectId));
                var payoutResponse = await OrganizationProjectActivityEndpoints.ListPayoutsAsync(association.RegisteredOrganizationId,
                    1, officerCaller, new DefaultHttpContext(), writer, default);
                var payoutHistory = Assert.IsType<OrganizationActivityPage<OrganizationPayoutEntry>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(payoutResponse).Value);
                Assert.NotEmpty(payoutHistory.Items);
                Assert.All(payoutHistory.Items, item => Assert.Equal(project.Id, item.ProjectId));
                Assert.Contains(payoutHistory.Items, item => item.IsAdvance);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await OrganizationProjectActivityEndpoints.ListPayoutsAsync(association.RegisteredOrganizationId,
                        1, moonCaller, new DefaultHttpContext(), writer, default));
                var projectResponse = await OrganizationProjectActivityEndpoints.ListProjectsAsync(association.RegisteredOrganizationId,
                    1, officerCaller, new DefaultHttpContext(), writer, default);
                var projectHistory = Assert.IsType<OrganizationActivityPage<OrganizationProjectEntry>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(projectResponse).Value);
                Assert.Equal("operationally_closed", Assert.Single(projectHistory.Items).Status);
                var startupLifecycle = await ProjectLifecyclePanelEndpoints.ReadStartupAsync(project.Id, authorCaller,
                    new DefaultHttpContext(), writer, default);
                var lifecycle = Assert.IsType<ProjectLifecycleView>(Assert.IsAssignableFrom<IValueHttpResult>(startupLifecycle).Value);
                Assert.Equal("operationally_closed", lifecycle.Status);
                Assert.NotNull(lifecycle.StartedAtUtc);
                Assert.NotNull(lifecycle.CompletedAtUtc);
                Assert.Contains(lifecycle.Reports, report => report.Stage is null && report.Status == ApprovedReportingBoundary.Approved);
                var ainehFollowup = await ProjectLifecyclePanelEndpoints.ListAinehAsync(1, principalCaller,
                    new DefaultHttpContext(), writer, default);
                var followup = Assert.IsType<AinehFollowupPage>(Assert.IsAssignableFrom<IValueHttpResult>(ainehFollowup).Value);
                Assert.Equal(project.Id, Assert.Single(followup.Items).ProjectId);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await ProjectLifecyclePanelEndpoints.ReadAinehAsync(project.Id, authorCaller, new DefaultHttpContext(), writer, default));
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await ProjectLifecyclePanelEndpoints.ReadStartupAsync(project.Id, principalCaller, new DefaultHttpContext(), writer, default));
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OrganizationReceiptEndpoints.ListAsync(
                    association.RegisteredOrganizationId, 1, moonCaller, new DefaultHttpContext(), writer, default));
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OrganizationReceiptEndpoints.ListAsync(
                    Guid.NewGuid(), 1, officerCaller, new DefaultHttpContext(), writer, default));
            }
            Assert.Empty(await db.FundingPayments.ToListAsync());
            var company = new Organization { Name = "Company fixture", Type = "company" };
            var unrelatedCompany = new Organization { Name = "Unrelated company fixture", Type = "company" };
            var companyUser = new AppUser { ExternalSubject = "fixture-company-sponsor" };
            var unrelatedUser = new AppUser { ExternalSubject = "fixture-other-company" };
            db.Organizations.AddRange(company, unrelatedCompany);
            db.Users.AddRange(companyUser, unrelatedUser);
            db.Memberships.AddRange(
                new Membership { UserId = companyUser.Id, OrganizationId = company.Id, RoleId = SystemRoles.CompanyId },
                new Membership { UserId = unrelatedUser.Id, OrganizationId = unrelatedCompany.Id, RoleId = SystemRoles.CompanyId });
            await db.SaveChangesAsync();
            RecordDirectReceiptResult recordedCompanyReceipt;
            await using (var writer = Db())
            {
                var bank = new OrganizationBankEvidence(150_000, DateTimeOffset.UtcNow,
                    "FIXTURE-RECEIPT-123", "statement", "fixture-statement", true);
                var input = new ManualOrganizationReceipt(Guid.NewGuid(), "COMPANY", company.Id, null, bank);
                var http = new DefaultHttpContext();
                var result = await OrganizationBankRecording.RecordReceiptAsync(association.RegisteredOrganizationId,
                    project.Id, input, officerCaller, http, writer, default);
                recordedCompanyReceipt = Assert.IsType<RecordDirectReceiptResult>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
                Assert.Equal("recorded", recordedCompanyReceipt.Code);
                var duplicate = await OrganizationBankRecording.RecordReceiptAsync(association.RegisteredOrganizationId,
                    project.Id, input with { CommandId = Guid.NewGuid() }, officerCaller, http, writer, default);
                Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(duplicate).StatusCode);
                var individual = await OrganizationBankRecording.RecordReceiptAsync(association.RegisteredOrganizationId,
                    project.Id, new(Guid.NewGuid(), "INDIVIDUAL", null, "09120000000",
                        bank with { TransactionReference = "FIXTURE-INDIVIDUAL-123" }), officerCaller, http, writer, default);
                Assert.Equal("recorded", Assert.IsType<RecordDirectReceiptResult>(
                    Assert.IsAssignableFrom<IValueHttpResult>(individual).Value).Code);
            }

            ClaimsPrincipal CompanyCaller(AppUser account) => new(new ClaimsIdentity(
                [new Claim("sub", account.ExternalSubject), new Claim("roles", SystemRoles.Company)], "fixture"));
            await using (var writer = Db())
            {
                var own = await CompanyReceiptEndpoints.ListAsync(1, CompanyCaller(companyUser), new DefaultHttpContext(), writer, default);
                var companyPage = Assert.IsType<CompanyReceiptPage>(Assert.IsAssignableFrom<IValueHttpResult>(own).Value);
                var visible = Assert.Single(companyPage.Items);
                Assert.Equal(recordedCompanyReceipt.ReceiptId, visible.ReceiptId);
                Assert.Equal("150000", visible.AmountRial);
                var detail = await CompanyReceiptEndpoints.DetailAsync(visible.ReceiptId, CompanyCaller(companyUser), new DefaultHttpContext(), writer, default);
                Assert.Equal(visible,Assert.IsType<CompanyReceiptItem>(Assert.IsAssignableFrom<IValueHttpResult>(detail).Value));
                var hidden = await CompanyReceiptEndpoints.DetailAsync(visible.ReceiptId, CompanyCaller(unrelatedUser), new DefaultHttpContext(), writer, default);
                Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(hidden).StatusCode);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await CompanyReceiptEndpoints.DetailAsync(visible.ReceiptId, officerCaller, new DefaultHttpContext(), writer, default));
                var unrelated = await CompanyReceiptEndpoints.ListAsync(1, CompanyCaller(unrelatedUser), new DefaultHttpContext(), writer, default);
                Assert.Empty(Assert.IsType<CompanyReceiptPage>(Assert.IsAssignableFrom<IValueHttpResult>(unrelated).Value).Items);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await CompanyReceiptEndpoints.ListAsync(1, officerCaller, new DefaultHttpContext(), writer, default));
            }
            db.CompanyApplications.Add(new()
            {
                Name = company.Name, NationalIdentifier = "00123456789", RegistrationNumber = "1234", LegalForm = "Fixture",
                RegistrationDate = "1404/01/01", ActivityField = "Fixture", Province = "Fixture", City = "Fixture",
                Address = "Fixture", PostalCode = "0123456789", RepresentativeFirstName = "Fixture",
                RepresentativeLastName = "Representative", RepresentativeNationalId = "0123456789",
                RepresentativePosition = "Fixture", Mobile = "09120000000", Email = "fixture@example.test",
                EconomicCode = "123", TaxIdentifier = "123", TaxFileStatus = "Fixture", TaxOffice = "Fixture tax office", TaxOfficeCode = "4005",
                TrackingCode = "1234567890", Status = "approved", ActivatedOrganizationId = company.Id,
                RepresentativeLetter = [], EstablishmentNotice = [], ArticlesOfAssociation = [], LatestChangesNotice = [],
            });
            await db.SaveChangesAsync();
            var issuerConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TaxCertificates:EmdadOrganizationId"] = association.RegisteredOrganizationId.ToString("D"),
                ["TaxCertificates:AuthorizedIssuerSubject"] = officer.ExternalSubject,
            }).Build();
            await using (var writer = Db())
            {
                var receiptId = recordedCompanyReceipt.ReceiptId!.Value;
                var http = new DefaultHttpContext();
                var wrong = await TaxCertificateEndpoints.RequestAsync(new(receiptId), CompanyCaller(unrelatedUser),
                    http, writer, issuerConfig, default);
                Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(wrong).StatusCode);
                var requested = await TaxCertificateEndpoints.RequestAsync(new(receiptId), CompanyCaller(companyUser),
                    http, writer, issuerConfig, default);
                Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(requested).StatusCode);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await TaxCertificateEndpoints.IssueAsync(association.RegisteredOrganizationId, receiptId, new("123/الف"),
                        moonCaller, http, writer, issuerConfig, default));
                var issuer = new SetTaxCertificateIssuer(officer.Id, "fixture-authorization", null);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await TaxCertificateIssuerSettings.SetAsync(association.RegisteredOrganizationId, issuer,
                        officerCaller, http, writer, issuerConfig, default));
                Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                    await TaxCertificateIssuerSettings.SetAsync(association.RegisteredOrganizationId, issuer,
                        moonCaller, http, writer, issuerConfig, default)).StatusCode);
                Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                    await TaxCertificateIssuerSettings.SetAsync(association.RegisteredOrganizationId, issuer,
                        moonCaller, http, writer, issuerConfig, default)).StatusCode);
                var missingSignature = await TaxCertificateEndpoints.IssueAsync(association.RegisteredOrganizationId, receiptId,
                    new("123/الف"), officerCaller, http, writer, issuerConfig, default);
                Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missingSignature).StatusCode);
                Assert.False(await writer.AuditEvents.AnyAsync(x => x.Action == "tax_certificate.issued"));
                var issuerDesignation = await writer.AuditEvents.AsNoTracking().SingleAsync(x => x.Action == "tax_certificate.issuer_recorded");
                using var signatureSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(32, 16));
                signatureSurface.Canvas.Clear(SkiaSharp.SKColors.Transparent);
                using var signaturePaint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black };
                signatureSurface.Canvas.DrawLine(2, 2, 28, 12, signaturePaint);
                using var signatureImage = signatureSurface.Snapshot();
                using var signaturePng = signatureImage.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                var signatureApproval = new TaxCertificateIssuerSettings.SignatureChange(issuerDesignation.Id, null, true,
                    "Fixture title", "fixture-signature-authorization", Convert.ToBase64String(signaturePng.ToArray()));
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await TaxCertificateIssuerSettings.SetSignatureAsync(association.RegisteredOrganizationId,
                        signatureApproval, officerCaller, http, writer, issuerConfig, default));
                Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                    await TaxCertificateIssuerSettings.SetSignatureAsync(association.RegisteredOrganizationId,
                        signatureApproval, moonCaller, http, writer, issuerConfig, default)).StatusCode);
                Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                    await TaxCertificateIssuerSettings.SetSignatureAsync(association.RegisteredOrganizationId,
                        signatureApproval, moonCaller, http, writer, issuerConfig, default)).StatusCode);
                var issued = await TaxCertificateEndpoints.IssueAsync(association.RegisteredOrganizationId, receiptId,
                    new("123/الف"), officerCaller, http, writer, issuerConfig, default);
                Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(issued).StatusCode);
                var own = await TaxCertificateEndpoints.ListCompanyAsync(CompanyCaller(companyUser), http, writer, default);
                var visible = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<TaxCertificateView>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(own).Value));
                Assert.Equal("123/الف", visible.LetterNumber);
                Assert.NotNull(visible.IssuedAtUtc);
                Assert.Null(visible.Document);
                var detailResult = await TaxCertificateEndpoints.DetailCompanyAsync(receiptId, CompanyCaller(companyUser), http, writer, default);
                var signed = Assert.IsType<TaxCertificateView>(Assert.IsAssignableFrom<IValueHttpResult>(detailResult).Value);
                Assert.NotNull(signed.Document);
                Assert.Equal("4005", signed.Document.TaxOfficeCode);
                Assert.Equal("Fixture title", signed.Document.SignerTitle);
                Assert.Equal(signed.Document.SignatureDigest, TaxCertificateSignatureArtifact.Digest(Convert.FromBase64String(signed.Document.SignaturePngBase64)));
                Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await TaxCertificateEndpoints.DetailCompanyAsync(receiptId, CompanyCaller(unrelatedUser), http, writer, default)).StatusCode);
                var unrelated = await TaxCertificateEndpoints.ListCompanyAsync(CompanyCaller(unrelatedUser), http, writer, default);
                Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<TaxCertificateView>>(
                    Assert.IsAssignableFrom<IValueHttpResult>(unrelated).Value));
                var designation = await writer.AuditEvents.AsNoTracking().SingleAsync(x => x.Action == "tax_certificate.issuer_recorded");
                Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                    await TaxCertificateIssuerSettings.SetAsync(association.RegisteredOrganizationId,
                        new(null, "fixture-revocation", designation.Id), moonCaller, http, writer, issuerConfig, default)).StatusCode);
                var historical = Assert.IsType<TaxCertificateView>(Assert.IsAssignableFrom<IValueHttpResult>(await TaxCertificateEndpoints.DetailCompanyAsync(receiptId, CompanyCaller(companyUser), http, writer, default)).Value);
                Assert.Equal(signed.Document, historical.Document);
                foreach(var sql in new[]{"DELETE FROM moon.tax_certificate_signature_artifacts",
                    "UPDATE moon.tax_certificate_signature_artifacts SET \"Data\"=decode('01','hex')",
                    "TRUNCATE moon.tax_certificate_signature_artifacts"})
                {
                    await using var mutation=Db();
                    var rejected=await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>mutation.Database.ExecuteSqlRawAsync(sql));
                    Assert.Equal("23514",rejected.SqlState);
                }
                var retained=Assert.IsType<TaxCertificateView>(Assert.IsAssignableFrom<IValueHttpResult>(
                    await TaxCertificateEndpoints.DetailCompanyAsync(receiptId,CompanyCaller(companyUser),http,writer,default)).Value);
                Assert.Equal(signed.Document,retained.Document);
                Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
                    await TaxCertificateEndpoints.IssueAsync(association.RegisteredOrganizationId, receiptId, new("123/الف"),
                        officerCaller, http, writer, issuerConfig, default));
            }
            await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM moon.direct_contribution_reservations"));
        }
        else
        {
            Assert.Equal(ambiguousPublication?"publication_request_ambiguous":"project_not_approved",(await Publish()).Code);
            Assert.Empty(await PublicProjectCatalog.ListAsync(db,project.Id));
            Assert.False(await db.AuditEvents.AnyAsync(x=>x.Action==ApprovedProjectPublication.CompletedAction));
        }
        Assert.Empty(await db.FundingCommitments.ToListAsync());
    }
}
