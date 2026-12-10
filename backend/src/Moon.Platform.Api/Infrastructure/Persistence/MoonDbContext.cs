using Moon.Platform.Api.Modules.Support;
using Moon.Platform.Api.Modules.AdminManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.StartupRegistration;
using Moon.Platform.Api.Modules.CompanyRegistration;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Infrastructure.Persistence;

public sealed class MoonDbContext(DbContextOptions<MoonDbContext> options) : DbContext(options)
{
    public DbSet<StartupApplication> StartupApplications => Set<StartupApplication>();
    public DbSet<CompanyApplication> CompanyApplications => Set<CompanyApplication>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<InternalUserRequest> InternalUserRequests => Set<InternalUserRequest>();
    public DbSet<PublicFooterContactSettings> PublicFooterContactSettings => Set<PublicFooterContactSettings>();
    public DbSet<AdminUserProvisioningRequest> AdminUserProvisioningRequests => Set<AdminUserProvisioningRequest>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<MehradIdentityLink> MehradIdentityLinks => Set<MehradIdentityLink>();
    public DbSet<MehradSsoHandoff> MehradSsoHandoffs => Set<MehradSsoHandoff>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<DelegatedCapabilityEvent> DelegatedCapabilityEvents => Set<DelegatedCapabilityEvent>();
    public DbSet<PrincipalDesignationEvent> PrincipalDesignationEvents => Set<PrincipalDesignationEvent>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectVersion> ProjectVersions => Set<ProjectVersion>();
    public DbSet<ProjectReceivingOrganization> ProjectReceivingOrganizations => Set<ProjectReceivingOrganization>();
    public DbSet<ProjectEvaluation> ProjectEvaluations => Set<ProjectEvaluation>();
    public DbSet<ProjectDecision> ProjectDecisions => Set<ProjectDecision>();
    public DbSet<DirectContributionReservation> DirectContributionReservations => Set<DirectContributionReservation>();
    public DbSet<DirectReservationResolution> DirectReservationResolutions => Set<DirectReservationResolution>();
    public DbSet<DirectFundingReceipt> DirectFundingReceipts => Set<DirectFundingReceipt>();
    public DbSet<OfficialAccountEvent> OfficialAccountEvents => Set<OfficialAccountEvent>();
    public DbSet<FundingCommitment> FundingCommitments => Set<FundingCommitment>();
    public DbSet<FundingPayment> FundingPayments => Set<FundingPayment>();
    public DbSet<PaymentWebhookReceipt> PaymentWebhookReceipts => Set<PaymentWebhookReceipt>();
    public DbSet<LedgerJournal> LedgerJournals => Set<LedgerJournal>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ReplaceService<IModelCustomizer, MoonExecutionModelCustomizer>();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAuditAppendOnly();
        GuardMehradLinksAppendOnly();
        if(ChangeTracker.Entries<DirectContributionReservation>().Any(e=>e.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<DirectReservationResolution>().Any(e=>e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Reservation history is append-only.");
        if (ChangeTracker.Entries<DirectFundingReceipt>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Direct receipt history is append-only.");
        if (ChangeTracker.Entries<DelegatedCapabilityEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Delegation history is append-only.");
        if (ChangeTracker.Entries<OfficialAccountEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Official account history is append-only.");
        if (ChangeTracker.Entries<PrincipalDesignationEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Principal designation history is append-only.");
        GuardLockedProjectVersions();
        GuardFinalEvaluations();
        GuardDecisionsAppendOnly();
        GuardPublishedProjects();
        GuardCommitmentTerms();
        GuardPaymentTerms();
        GuardWebhookReceiptsAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAuditAppendOnly();
        GuardMehradLinksAppendOnly();
        if(ChangeTracker.Entries<DirectContributionReservation>().Any(e=>e.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<DirectReservationResolution>().Any(e=>e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Reservation history is append-only.");
        if (ChangeTracker.Entries<DirectFundingReceipt>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Direct receipt history is append-only.");
        if (ChangeTracker.Entries<DelegatedCapabilityEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Delegation history is append-only.");
        if (ChangeTracker.Entries<OfficialAccountEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Official account history is append-only.");
        if (ChangeTracker.Entries<PrincipalDesignationEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Principal designation history is append-only.");
        GuardLockedProjectVersions();
        GuardFinalEvaluations();
        GuardDecisionsAppendOnly();
        GuardPublishedProjects();
        GuardCommitmentTerms();
        GuardPaymentTerms();
        GuardWebhookReceiptsAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("moon");
        modelBuilder.Entity<InternalUserRequest>(b =>
        {
            b.ToTable("internal_user_requests", "moon");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Panel).HasMaxLength(20).IsRequired();
            b.Property(x => x.Mobile).HasMaxLength(11).IsRequired();
            b.Property(x => x.FirstName).HasMaxLength(99);
            b.Property(x => x.LastName).HasMaxLength(99);
            b.Property(x => x.DefinedBy).HasMaxLength(200).IsRequired();
            b.Property(x => x.ApprovedBy).HasMaxLength(200);
            b.HasIndex(x => x.Mobile).IsUnique();
            b.HasIndex(x => x.ApprovalCommandId).IsUnique();
            b.HasIndex(x => x.KeycloakSubject).IsUnique();
            b.HasIndex(x => x.ActivationUserId).IsUnique();
            b.HasIndex(x => new { x.Panel, x.OrganizationId });
        });
        modelBuilder.Entity<SupportTicket>(entity =>
        {
            entity.ToTable("support_tickets");
            entity.Property(x => x.Revision).IsConcurrencyToken();
            entity.HasIndex(x => x.TrackingCode).IsUnique();
            entity.HasIndex(x => x.SubmittedAtUtc);
        });
        modelBuilder.Entity<PublicFooterContactSettings>(entity =>
        {
            entity.ToTable("public_footer_contact_settings", "moon");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Phone).HasMaxLength(40);
            entity.Property(x => x.Email).HasMaxLength(254);
            entity.Property(x => x.Address).HasMaxLength(500);
            entity.Property(x => x.InstagramUrl).HasMaxLength(500);
            entity.Property(x => x.LinkedInUrl).HasMaxLength(500);
            entity.Property(x => x.TelegramUrl).HasMaxLength(500);
            entity.Property(x => x.BaleUrl).HasMaxLength(500);
            entity.Property(x => x.Revision).IsConcurrencyToken();
        });
        modelBuilder.Entity<AdminUserProvisioningRequest>(entity =>
        {
            entity.ToTable("admin_user_provisioning_requests", "moon");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.PayloadDigest).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreatedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.KeycloakSubject).HasMaxLength(36);
            entity.HasIndex(x => x.KeycloakSubject).IsUnique();
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CompanyApplication>(entity =>
        {
            entity.ToTable("company_applications");
            entity.HasIndex(application => application.TrackingCode).IsUnique();
        });
        modelBuilder.Entity<StartupApplication>(entity =>
        {
            entity.ToTable("startup_applications");
            entity.HasIndex(application => application.TrackingCode).IsUnique();
        });

        modelBuilder.Entity<Organization>(entity =>
        {
            entity.ToTable("organizations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Type).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => new { x.Type, x.Status });
        });

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(200);
            entity.HasIndex(x => x.ExternalSubject).IsUnique();
        });

        modelBuilder.Entity<MehradIdentityLink>(entity =>
        {
            entity.ToTable("mehrad_identity_links");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.MerchantId, x.MehradSubject }).IsUnique();
            entity.HasIndex(x => new { x.MerchantId, x.UserId }).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MehradSsoHandoff>(entity =>
        {
            entity.ToTable("mehrad_sso_handoffs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProofSha256).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.ExpiresAtUtc);
            entity.HasIndex(x => new { x.MerchantId, x.MehradSubject });
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_mehrad_sso_handoffs_consumed_after_created",
                "\"ConsumedAtUtc\" IS NULL OR \"ConsumedAtUtc\" >= \"CreatedAtUtc\""));
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("roles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
            entity.HasData(SystemRoles.Seed());
        });

        modelBuilder.Entity<Membership>(entity =>
        {
            entity.ToTable("memberships");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.UserId, x.OrganizationId, x.RoleId }).IsUnique();
            entity.HasIndex(x => new { x.OrganizationId, x.IsActive });
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DelegatedCapabilityEvent>(entity =>
        {
            entity.ToTable("delegated_capability_events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.ScopeKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Operation).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TargetSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.CorrelationId).IsUnique();
            entity.HasIndex(x => new { x.ScopeKey, x.TargetUserId, x.Operation, x.Revision }).IsUnique();
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<DelegatedCapabilityEvent>().WithMany().HasForeignKey(x => x.PreviousEventId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PrincipalDesignationEvent>().WithMany().HasForeignKey(x => x.ActorAcceptanceEventId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PrincipalDesignationEvent>(entity =>
        {
            entity.ToTable("principal_designation_events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.ScopeKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TargetSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EvidenceRef).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => new { x.ScopeKey, x.Revision }).IsUnique();
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PrincipalDesignationEvent>().WithMany().HasForeignKey(x => x.PreviousEventId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("projects");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CreatedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PublishedBySubject).HasMaxLength(200);
            entity.HasIndex(x => new { x.OrganizationId, x.Status });
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectVersion>(entity =>
        {
            entity.ToTable("project_versions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(8000).IsRequired();
            entity.Property(x => x.ProposalDataJson).HasColumnType("jsonb");
            entity.Property(x => x.CoverImageDigest).HasMaxLength(64);
            entity.Property(x => x.PrivateDocumentDigest).HasMaxLength(64);
            entity.Property(x => x.FundingTargetCurrency).HasMaxLength(3);
            entity.Property(x => x.CreatedBySubject).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.VersionNumber }).IsUnique();
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectCoverImage>(entity =>
        {
            entity.ToTable("project_cover_images");
            entity.HasKey(x => x.VersionId);
            entity.Property(x => x.VersionId).ValueGeneratedNever();
            entity.Property(x => x.Data).IsRequired();
            entity.HasOne<ProjectVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TaxCertificateSignatureArtifact>(entity =>
        {
            entity.ToTable("tax_certificate_signature_artifacts");
            entity.HasKey(x => x.RevisionId);
            entity.Property(x => x.RevisionId).ValueGeneratedNever();
            entity.Property(x => x.Data).IsRequired();
        });

        modelBuilder.Entity<ProjectPrivateDocument>(entity =>
        {
            entity.ToTable("project_private_documents");
            entity.HasKey(x => x.VersionId);
            entity.Property(x => x.VersionId).ValueGeneratedNever();
            entity.Property(x => x.Data).IsRequired();
            entity.HasOne<ProjectVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectReceivingOrganization>(entity =>
        {
            entity.ToTable("project_receiving_organizations");
            entity.HasKey(x => x.ProjectId);
            entity.Property(x => x.ProjectId).ValueGeneratedNever();
            entity.HasIndex(x => x.AssociationId).IsUnique();
            entity.Property(x => x.SelectedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(120).IsRequired();
            entity.HasOne<ProjectVersion>().WithMany()
                .HasForeignKey(x => new { x.ProjectId, x.ReviewedVersionNumber })
                .HasPrincipalKey(x => new { x.ProjectId, x.VersionNumber }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.RegisteredOrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectEvaluation>(entity =>
        {
            entity.ToTable("project_evaluations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.EvaluatorSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AssignedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ConflictReason).HasMaxLength(2000);
            entity.Property(x => x.Recommendation).HasMaxLength(32);
            entity.Property(x => x.Rationale).HasMaxLength(4000);
            entity.HasIndex(x => new { x.ProjectId, x.ProjectVersionId, x.Status });
            entity.HasIndex(x => new { x.EvaluatorSubject, x.Status });
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectVersion>().WithMany().HasForeignKey(x => x.ProjectVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectDecision>(entity =>
        {
            entity.ToTable("project_decisions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.DecidedBySubject).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.ProjectId).IsUnique();
            entity.HasIndex(x => x.EvaluationId).IsUnique();
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectEvaluation>().WithMany().HasForeignKey(x => x.EvaluationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DirectContributionReservation>(entity =>
        {
            entity.ToTable("direct_contribution_reservations");
            entity.HasKey(x=>x.Id);
            entity.Property(x=>x.Id).ValueGeneratedNever();
            entity.Property(x=>x.ContributorKind).HasMaxLength(20).IsRequired();
            entity.Property(x=>x.EvidenceRef).HasMaxLength(200).IsRequired();
            entity.HasOne<Project>().WithMany().HasForeignKey(x=>x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectVersion>().WithMany().HasForeignKey(x=>x.ProjectVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x=>x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OfficialAccountEvent>().WithMany().HasForeignKey(x=>x.AccountVerificationEventId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DirectReservationResolution>(entity =>
        {
            entity.ToTable("direct_reservation_resolutions");
            entity.HasKey(x=>x.ReservationId);
            entity.Property(x=>x.ReservationId).ValueGeneratedNever();
            entity.Property(x=>x.EvidenceRef).HasMaxLength(200).IsRequired();
            entity.Property(x=>x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.HasIndex(x=>x.CommandId).IsUnique();
            entity.HasIndex(x=>x.ReceiptId).IsUnique();
            entity.HasOne<DirectContributionReservation>().WithMany().HasForeignKey(x=>x.ReservationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<DirectFundingReceipt>().WithMany().HasForeignKey(x=>x.ReceiptId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DirectFundingReceipt>(entity =>
        {
            entity.ToTable("direct_funding_receipts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.ContributorKind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.TransactionFingerprint).HasMaxLength(64).IsRequired();
            entity.Property(x => x.EvidenceRef).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ReconciliationEvidenceRef).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.CommandId).IsUnique();
            entity.HasIndex(x => x.TransactionFingerprint).IsUnique();
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProjectVersion>().WithMany().HasForeignKey(x => x.ProjectVersionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OfficialAccountEvent>().WithMany().HasForeignKey(x => x.AccountVerificationEventId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OfficialAccountEvent>(entity =>
        {
            entity.ToTable("official_account_events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EvidenceRef).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => new { x.OrganizationId, x.Revision }).IsUnique();
            entity.HasIndex(x => x.CorrelationId).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OfficialAccountEvent>().WithMany().HasForeignKey(x => x.PreviousEventId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FundingCommitment>(entity =>
        {
            entity.ToTable("funding_commitments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CommittedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => new { x.CommittedBySubject, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.ProjectId, x.Status });
            entity.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FundingPayment>(entity =>
        {
            entity.ToTable("funding_payments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.InitiatedBySubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Provider).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ProviderReference).HasMaxLength(200);
            entity.Property(x => x.RedirectUrl).HasMaxLength(2000);
            entity.Property(x => x.IntentFailureCode).HasMaxLength(120);
            entity.Property(x => x.ReconciliationIdempotencyKey).HasMaxLength(128);
            entity.Property(x => x.ReconciledBySubject).HasMaxLength(200);
            entity.HasIndex(x => new { x.InitiatedBySubject, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.Provider, x.ProviderReference }).IsUnique();
            entity.HasIndex(x => new { x.CommitmentId, x.Status });
            entity.HasOne<FundingCommitment>().WithMany().HasForeignKey(x => x.CommitmentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentWebhookReceipt>(entity =>
        {
            entity.ToTable("payment_webhook_receipts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(80).IsRequired();
            entity.Property(x => x.EventId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.ProviderReference).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PayloadVersion).HasMaxLength(32).IsRequired();
            entity.Property(x => x.PayloadSha256).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.Provider, x.EventId }).IsUnique();
            entity.HasIndex(x => x.PaymentId);
            entity.HasOne<FundingPayment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("audit_events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ActorSubject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(120).IsRequired();
            entity.Property(x => x.SubjectType).HasMaxLength(120).IsRequired();
            entity.Property(x => x.SubjectId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.OrganizationId).HasMaxLength(64);
            entity.Property(x => x.ProjectId).HasMaxLength(64);
            entity.Property(x => x.IpAddress).HasMaxLength(64);
            entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.OccurredAtUtc);
            entity.HasIndex(x => x.CorrelationId);
            entity.HasIndex(x => new { x.SubjectType, x.SubjectId });
        });
    }

    private void GuardMehradLinksAppendOnly()
    {
        if (ChangeTracker.Entries<MehradIdentityLink>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Mehrad identity links are immutable.");
    }

    private void GuardAuditAppendOnly()
    {
        var illegalMutation = ChangeTracker.Entries<AuditEvent>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (illegalMutation)
        {
            throw new InvalidOperationException("Audit events are append-only and cannot be modified or deleted.");
        }
    }

    private void GuardLockedProjectVersions()
    {
        var illegalMutation = ChangeTracker.Entries<ProjectVersion>()
            .Any(entry =>
                (entry.State is EntityState.Modified or EntityState.Deleted)
                && entry.OriginalValues.GetValue<bool>(nameof(ProjectVersion.IsLocked)));

        if (illegalMutation)
        {
            throw new InvalidOperationException("Locked project versions are immutable and cannot be modified or deleted.");
        }
    }

    private void GuardFinalEvaluations()
    {
        var illegalMutation = ChangeTracker.Entries<ProjectEvaluation>()
            .Any(entry =>
                (entry.State is EntityState.Modified or EntityState.Deleted)
                && entry.OriginalValues.GetValue<string>(nameof(ProjectEvaluation.Status))
                    is EvaluationStatuses.Completed or EvaluationStatuses.ConflictDeclared);

        if (illegalMutation)
        {
            throw new InvalidOperationException("Completed or conflict-disqualified evaluations are immutable.");
        }
    }

    private void GuardDecisionsAppendOnly()
    {
        var illegalMutation = ChangeTracker.Entries<ProjectDecision>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (illegalMutation)
        {
            throw new InvalidOperationException("Project decisions are append-only and cannot be modified or deleted.");
        }
    }

    private void GuardPublishedProjects()
    {
        var illegalMutation = ChangeTracker.Entries<Project>()
            .Any(entry =>
                (entry.State is EntityState.Modified or EntityState.Deleted)
                && entry.OriginalValues.GetValue<string>(nameof(Project.Status)) == ProjectStatuses.Published);

        if (illegalMutation)
        {
            throw new InvalidOperationException("Published projects are immutable and cannot be modified or deleted.");
        }
    }

    private void GuardCommitmentTerms()
    {
        var illegalMutation = ChangeTracker.Entries<FundingCommitment>()
            .Any(entry =>
                entry.State == EntityState.Deleted
                || entry.State == EntityState.Modified
                && (entry.OriginalValues.GetValue<Guid>(nameof(FundingCommitment.ProjectId))
                        != entry.CurrentValues.GetValue<Guid>(nameof(FundingCommitment.ProjectId))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingCommitment.CommittedBySubject))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingCommitment.CommittedBySubject))
                    || entry.OriginalValues.GetValue<long>(nameof(FundingCommitment.AmountMinor))
                        != entry.CurrentValues.GetValue<long>(nameof(FundingCommitment.AmountMinor))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingCommitment.Currency))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingCommitment.Currency))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingCommitment.IdempotencyKey))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingCommitment.IdempotencyKey))
                    || entry.OriginalValues.GetValue<DateTimeOffset>(nameof(FundingCommitment.CreatedAtUtc))
                        != entry.CurrentValues.GetValue<DateTimeOffset>(nameof(FundingCommitment.CreatedAtUtc))));

        if (illegalMutation)
        {
            throw new InvalidOperationException("Funding commitment terms are immutable and commitments cannot be deleted.");
        }
    }

    private void GuardPaymentTerms()
    {
        var illegalMutation = ChangeTracker.Entries<FundingPayment>()
            .Any(entry =>
                entry.State == EntityState.Deleted
                || entry.State == EntityState.Modified
                && (entry.OriginalValues.GetValue<Guid>(nameof(FundingPayment.CommitmentId))
                        != entry.CurrentValues.GetValue<Guid>(nameof(FundingPayment.CommitmentId))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingPayment.InitiatedBySubject))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingPayment.InitiatedBySubject))
                    || entry.OriginalValues.GetValue<long>(nameof(FundingPayment.AmountMinor))
                        != entry.CurrentValues.GetValue<long>(nameof(FundingPayment.AmountMinor))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingPayment.Currency))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingPayment.Currency))
                    || entry.OriginalValues.GetValue<string>(nameof(FundingPayment.IdempotencyKey))
                        != entry.CurrentValues.GetValue<string>(nameof(FundingPayment.IdempotencyKey))
                    || entry.OriginalValues.GetValue<DateTimeOffset>(nameof(FundingPayment.CreatedAtUtc))
                        != entry.CurrentValues.GetValue<DateTimeOffset>(nameof(FundingPayment.CreatedAtUtc))
                    || !string.IsNullOrEmpty(entry.OriginalValues.GetValue<string?>(nameof(FundingPayment.ProviderReference)))
                        && entry.OriginalValues.GetValue<string?>(nameof(FundingPayment.ProviderReference))
                            != entry.CurrentValues.GetValue<string?>(nameof(FundingPayment.ProviderReference))));

        if (illegalMutation)
        {
            throw new InvalidOperationException("Payment amount, currency, commitment, identity, idempotency key, and provider reference are immutable.");
        }
    }

    private void GuardWebhookReceiptsAppendOnly()
    {
        var illegalMutation = ChangeTracker.Entries<PaymentWebhookReceipt>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (illegalMutation)
        {
            throw new InvalidOperationException("Validated payment webhook receipts are append-only.");
        }
    }
}
