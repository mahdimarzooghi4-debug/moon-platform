using Moon.Platform.Api.Modules.Support;
using System.Security.Claims;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moon.Platform.Api.Common;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Authorization;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Mehrad;
using Moon.Platform.Api.Integrations.Payments;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.AdminManagement;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.StartupRegistration;
using Moon.Platform.Api.Modules.CompanyRegistration;
using Moon.Platform.Api.Modules.Projects;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// Private one-shot operator process, never a public HTTP route.
// Strip the exact mode argument before configuration parsing.
var ownerCommandMode = args.Length == 1 && args[0] == "--moon-owner-command";
var builder = WebApplication.CreateBuilder(ownerCommandMode ? [] : args);

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
// Default off. A dedicated persistent, protected key ring must be configured
// for any durable cross-replica activation of the mobile handoff.
builder.Services.AddDataProtection();

builder.Services.AddCors(options =>
{
    options.AddPolicy("frontend", policy =>
    {
        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
        }
    });
});

builder.Services.AddSingleton<LedgerIntegrityInterceptor>();
builder.Services.AddSingleton<ExecutionIntegrityInterceptor>();
var postgresConnectionString = builder.Configuration.GetConnectionString("Postgres");
var databaseUrl = builder.Configuration["DATABASE_URL"];
if (!string.IsNullOrWhiteSpace(databaseUrl))
{
    var databaseUri = new Uri(databaseUrl);
    var credentials = databaseUri.UserInfo.Split(':', 2);
    if (credentials.Length != 2)
        throw new InvalidOperationException("DATABASE_URL must include a username and password.");

    postgresConnectionString = new Npgsql.NpgsqlConnectionStringBuilder
    {
        Host = databaseUri.Host,
        Port = databaseUri.IsDefaultPort ? 5432 : databaseUri.Port,
        Database = Uri.UnescapeDataString(databaseUri.AbsolutePath.TrimStart('/')),
        Username = Uri.UnescapeDataString(credentials[0]),
        Password = Uri.UnescapeDataString(credentials[1]),
        SslMode = Npgsql.SslMode.Prefer
    }.ConnectionString;
}

builder.Services.AddDbContext<MoonDbContext>((serviceProvider, options) =>
{
    options.UseNpgsql(postgresConnectionString);
    options.ReplaceService<IModelCustomizer, MoonExecutionModelCustomizer>();
    options.AddInterceptors(
        serviceProvider.GetRequiredService<LedgerIntegrityInterceptor>(),
        serviceProvider.GetRequiredService<ExecutionIntegrityInterceptor>());
});

builder.Services.Configure<PaymentOptions>(builder.Configuration.GetSection(PaymentOptions.SectionName));
builder.Services.Configure<MessagingOptions>(builder.Configuration.GetSection(MessagingOptions.SectionName));

var outboxDispatchEnabled = builder.Configuration.GetValue<bool>($"{MessagingOptions.SectionName}:OutboxDispatchEnabled");
if (outboxDispatchEnabled)
{
    var configuredMessagingTransport = builder.Configuration[$"{MessagingOptions.SectionName}:Transport"] ?? "InMemory";
    builder.Services.AddMassTransit(registration =>
    {
        if (string.Equals(configuredMessagingTransport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        {
            registration.UsingRabbitMq((context, cfg) =>
            {
                var options = context.GetRequiredService<IOptions<MessagingOptions>>().Value;
                cfg.Host(options.RabbitMqHost, options.RabbitMqVirtualHost, host =>
                {
                    host.Username(options.RabbitMqUsername);
                    host.Password(options.RabbitMqPassword);
                });
                cfg.ConfigureEndpoints(context);
            });
        }
        else
        {
            registration.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
        }
    });

    builder.Services.AddHostedService<OutboxDispatcher>();
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    var authority = builder.Configuration["Authentication:Authority"];
    var audience = builder.Configuration["Authentication:Audience"];
    if (!string.IsNullOrWhiteSpace(authority)) options.Authority = authority;
    if (!string.IsNullOrWhiteSpace(audience)) options.Audience = audience;
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        NameClaimType = "preferred_username",
        RoleClaimType = "roles"
    };
    options.RequireHttpsMetadata = builder.Configuration.GetValue("Authentication:RequireHttpsMetadata", true);
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<MoonDbContext>();
            if (context.Principal is null || !await PrincipalSessionFence.AllowsAsync(db,
                context.Principal, DateTimeOffset.UtcNow, context.HttpContext.RequestAborted))
                context.Fail("Session authentication must be renewed.");
            else CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(context.Principal);
        }
    };
});

builder.Services.AddScoped<IAuditWriter, AuditWriter>();
builder.Services.AddScoped<IOutboxWriter, OutboxWriter>();
builder.Services.AddScoped<IIdentitySyncService, IdentitySyncService>();
builder.Services.AddScoped<MehradAccountLinkService>();
builder.Services.AddScoped<MehradSsoHandoffService>();
builder.Services.AddScoped<MehradKeycloakCandidateResolver>();
builder.Services.AddHttpClient<MehradSsoTokenClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<MehradIdTokenValidator>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<MehradIntrospectionClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<MehradProfileClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IAdminAccessService, AdminAccessService>();
builder.Services.AddScoped<IAdminManagementService, AdminManagementService>();
builder.Services.AddScoped<IOrganizationAccessService, OrganizationAccessService>();
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<IInitialProjectDecisionAdmission, SubmittedProjectDecisionAdmission>();
builder.Services.AddScoped<ApprovedProjectPublication>();
builder.Services.AddScoped<IProjectStartAdmission, RecordedFundingStartAdmission>();
if (builder.Configuration.GetValue<bool>("Funding:AutomaticClosureEnabled"))
    builder.Services.AddHostedService<DirectFundingClosureWorker>();
// Production uses the private API-only container volume. Development can use a local test path.
var productionReports = builder.Environment.IsProduction()
    && builder.Configuration.GetValue<bool>("Reports:ProductionStorageEnabled");
var reportRoot = productionReports ? "/var/lib/moon/reports" : builder.Configuration["Reports:PrivateArtifactRoot"];
if ((builder.Environment.IsDevelopment() || productionReports)
    && !builder.Configuration.GetValue<bool>("Database:MigrateOnly")
    && reportRoot is { Length: > 0 }
    && builder.Configuration.GetValue<int?>("Reports:MaxArtifactBytes") is int reportLimit
    && reportLimit > 0)
{
    builder.Services.AddSingleton<IReportArtifactStore>(new LocalReportArtifactStore(reportRoot));
    builder.Services.AddSingleton(new ReportArtifactIntakeOptions(reportLimit));
    builder.Services.AddScoped<IRecordedReportAdmission, StoredReportDraftAdmission>();
    builder.Services.AddScoped<ApprovedReportPublication>();
    builder.Services.AddScoped<StoppagePublication>();
    builder.Services.AddScoped<IResidualChoiceAdmission, RecordedResidualChoiceAdmission>();
    builder.Services.AddScoped<IProjectStoppageAdmission, StoredStoppageNoticeAdmission>();
    if (builder.Configuration.GetValue<bool>("Reports:AutomaticPublicationEnabled"))
        builder.Services.AddHostedService<ApprovedReportPublicationWorker>();
    builder.Services.AddScoped<ReportNotificationPreparation>();
    if (builder.Configuration.GetValue<bool>("Reports:NotificationPreparationEnabled"))
        builder.Services.AddHostedService<ReportNotificationPreparationWorker>();
    if (builder.Configuration.GetValue<bool>("ExternalServices:Sms:ReportNotificationsEnabled"))
        builder.Services.AddHostedService<ReportSmsDispatcher>();
}
if (!builder.Configuration.GetValue<bool>("Database:MigrateOnly")
    && builder.Configuration.GetValue("Projects:AutomaticPublicationEnabled", builder.Environment.IsProduction()))
    builder.Services.AddHostedService<ApprovedProjectPublicationWorker>();
builder.Services.AddScoped<IEvaluationService, EvaluationService>();
builder.Services.AddScoped<IFundingService, FundingService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<ILedgerService, LedgerService>();
builder.Services.AddScoped<IExecutionService, ExecutionService>();
builder.Services.AddScoped<IExecutionControlService, ExecutionControlService>();
builder.Services.AddScoped<IExecutionImpactService, ExecutionImpactService>();
builder.Services.AddScoped<IAuthorizationHandler, OrganizationMemberHandler>();

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(OrganizationPolicies.Member, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new OrganizationMemberRequirement());
    });
    options.AddPolicy(AdminAccessPolicies.SystemAdmin, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.SystemAdmin);
    });
    options.AddPolicy(EvaluationPolicies.Evaluator, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Evaluator);
    });
    options.AddPolicy(EvaluationPolicies.DecisionMaker, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.ProductOwner);
    });
    options.AddPolicy(ProjectPolicies.Publisher, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.ProductOwner);
    });
    options.AddPolicy(AinehWorkspaceAdmission.Policy, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context => AinehWorkspaceAdmission.HasProjectRole(context.User));
    });
    options.AddPolicy(PaymentPolicies.Finance, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Finance);
    });
    options.AddPolicy(ExecutionPolicies.Planner, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.ProductOwner);
    });
    options.AddPolicy(ExecutionPolicies.Reviewer, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Supervisor);
    });
    options.AddPolicy(ExecutionPolicies.ExpenseReviewer, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Finance);
    });
    options.AddPolicy(ExecutionPolicies.RiskManager, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Supervisor);
    });
    options.AddPolicy(ExecutionPolicies.FreezeManager, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Supervisor);
    });
    options.AddPolicy(ExecutionPolicies.Disburser, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Finance);
    });
    options.AddPolicy(ExecutionPolicies.ImpactReviewer, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Supervisor);
    });
    options.AddPolicy(ExecutionPolicies.ImpactPublisher, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.ProductOwner);
    });
    options.AddPolicy(ExecutionPolicies.CloseoutManager, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(SystemRoles.Supervisor);
    });
});

builder.Services.AddHttpClient<SmsIrProvider>(client => client.Timeout = TimeSpan.FromSeconds(10));
if (builder.Configuration.GetValue<bool>("ExternalServices:Sms:RegistrationNotificationsEnabled"))
    builder.Services.AddHostedService<RegistrationSmsDispatcher>();
if (builder.Configuration.GetValue<bool>("ExternalServices:Sms:PaymentConfirmationEnabled"))
    builder.Services.AddHostedService<DirectPaymentSmsDispatcher>();
builder.Services.AddScoped<ISmsProvider>(services =>
    string.Equals(builder.Configuration["ExternalServices:Sms:Provider"], "SmsIr", StringComparison.OrdinalIgnoreCase)
        ? services.GetRequiredService<SmsIrProvider>()
        : new DisabledSmsProvider());
builder.Services.AddSingleton<StartupMobileVerification>();
builder.Services.AddScoped<IDirectCheckoutStatusAccess, RecordedCheckoutStatusAccess>();
builder.Services.AddHttpClient<KeycloakAccountClient>(client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<IPaymentGateway, DisabledPaymentGateway>();

var otlpEndpoint = builder.Configuration["OpenTelemetry:OtlpEndpoint"];
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("moon-platform-api"))
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation(options =>
        {
            options.Filter = context => !context.Request.Path.StartsWithSegments(
                "/api/v1/integrations/mehrad/sso/callback", StringComparison.OrdinalIgnoreCase);
        }).AddHttpClientInstrumentation();
        if (Uri.TryCreate(otlpEndpoint, UriKind.Absolute, out var endpoint)) tracing.AddOtlpExporter(options => options.Endpoint = endpoint);
    })
    .WithMetrics(metrics =>
    {
        metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation();
        if (Uri.TryCreate(otlpEndpoint, UriKind.Absolute, out var endpoint)) metrics.AddOtlpExporter(options => options.Endpoint = endpoint);
    });

var app = builder.Build();

if (ownerCommandMode)
{
    // Retired central owner command: never fall through into host startup.
    Console.Error.WriteLine("central_owner_command_retired");
    Environment.ExitCode = 1;
    return;
}

if (builder.Configuration.GetValue<bool>("Database:MigrateOnly"))
{
    await using var migrationScope = app.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<MoonDbContext>();
    await migrationDb.Database.MigrateAsync();
    return;
}

if (builder.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<MoonDbContext>();
    await db.Database.MigrateAsync();
}

app.UseTrustedProxyHttps(builder.Configuration["ReverseProxy:TrustedProxyIp"]);
app.UseExceptionHandler();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseCors("frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live");

app.MapGet("/health/ready", async Task<IResult> (MoonDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
    return canConnect ? Results.Ok(new { status = "ready" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/api/v1/system", (HttpContext context) => Results.Ok(new
{
    service = "moon-platform-api",
    version = "0.15.0-admin-management",
    correlationId = context.TraceIdentifier
}));

app.MapPost("/api/v1/session/sync", async Task<IResult> (ClaimsPrincipal principal, HttpContext context, IIdentitySyncService identitySync, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(principal.FindFirstValue("sub"))) return Results.Unauthorized();
    var current = await identitySync.SyncAsync(principal, context.TraceIdentifier, context.Connection.RemoteIpAddress?.ToString(), cancellationToken);
    return current.IsActive ? Results.Ok(current) : Results.Forbid();
}).RequireAuthorization();

app.MapGet("/api/v1/me", async Task<IResult> (ClaimsPrincipal principal, IIdentitySyncService identitySync, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(principal.FindFirstValue("sub"))) return Results.Unauthorized();
    var current = await identitySync.GetCurrentAsync(principal, cancellationToken);
    if (current is null)
    {
        return Results.NotFound(new { code = "identity_not_synced", message = "Call POST /api/v1/session/sync after authentication." });
    }
    return current.IsActive ? Results.Ok(current) : Results.Forbid();
}).RequireAuthorization();

app.MapGet("/api/v1/organizations/{organizationId:guid}/access", (Guid organizationId) => Results.Ok(new
{
    organizationId,
    access = "member"
})).RequireAuthorization(OrganizationPolicies.Member);

app.MapStartupRegistrationEndpoints();
app.MapCompanyRegistrationEndpoints();
app.MapCompanyApplicationReviewEndpoints();
app.MapSupportEndpoints();
app.MapMehradSsoEndpoints();
app.MapAdminAccessEndpoints();
app.MapPanelDelegationEndpoints();
app.MapPrincipalAppointmentEndpoints();
app.MapAinehManagerReconciliationEndpoints();
app.MapInternalUserRequestEndpoints();
app.MapPrincipalAcceptanceEndpoints();
app.MapAdminDashboardEndpoints();
app.MapAdminManagementEndpoints();
app.MapAdminNewsImageEndpoints();
app.MapOrganizationPanelEndpoints();
app.MapOfficialAccountPanelEndpoints();
app.MapSettlementPanelEndpoints();
app.MapProjectEndpoints();
app.MapProjectOrganizationReviewEndpoints();
app.MapProjectLifecyclePanelEndpoints();
app.MapShortfallPlanEndpoints();
app.MapReportArtifactIntakeEndpoints();
app.MapApprovedReportPublicEndpoints();
app.MapEvaluationEndpoints();
app.MapFundingEndpoints();
app.MapPublicContributionEndpoints();
app.MapGuestCheckoutMobileEndpoints();
app.MapOrganizationReceiptEndpoints();
app.MapOrganizationBankRecording();
app.MapFinancialCorrectionPanelEndpoints();
app.MapAdminProjectFinanceEndpoints();
app.MapMoonOwnFinanceEndpoints();
app.MapCompanyReceiptEndpoints();
app.MapCompanySettingsEndpoints();
app.MapTaxCertificateEndpoints();
app.MapTaxCertificateIssuerSettings();
app.MapOrganizationProjectActivityEndpoints();
app.MapPaymentEndpoints();
app.MapLedgerEndpoints();
app.MapExecutionEndpoints();
app.MapExecutionControlEndpoints();
app.MapExecutionImpactEndpoints();

app.Run();

public partial class Program { }
