namespace Moon.Platform.Api.Modules.Identity;

public static class SystemRoles
{
    public const string ProductOwner = "product_owner";
    public const string Evaluator = "evaluator";
    public const string Company = "company";
    public const string Startup = "startup";
    public const string Finance = "finance";
    public const string Supervisor = "supervisor";
    // Retired: retained only for historical references and migration compatibility.
    public const string Auditor = "auditor";
    public const string SystemAdmin = "system_admin";

    public static readonly Guid ProductOwnerId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid EvaluatorId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    public static readonly Guid CompanyId = Guid.Parse("00000000-0000-0000-0000-000000000003");
    public static readonly Guid StartupId = Guid.Parse("00000000-0000-0000-0000-000000000004");
    public static readonly Guid FinanceId = Guid.Parse("00000000-0000-0000-0000-000000000005");
    public static readonly Guid SupervisorId = Guid.Parse("00000000-0000-0000-0000-000000000006");
    public static readonly Guid AuditorId = Guid.Parse("00000000-0000-0000-0000-000000000007");
    public static readonly Guid SystemAdminId = Guid.Parse("00000000-0000-0000-0000-000000000008");

    // Additive IAM role definitions. No membership or Keycloak assignment is seeded.
    public static readonly Guid CreativeHouseManagerId = Guid.Parse("00000000-0000-0000-0000-000000000009");
    public static readonly Guid OrganizationManagerId = Guid.Parse("00000000-0000-0000-0000-000000000010");
    public static readonly Guid MoonInternalUserId = Guid.Parse("00000000-0000-0000-0000-000000000011");
    public static readonly Guid CreativeHouseUserId = Guid.Parse("00000000-0000-0000-0000-000000000012");
    public static readonly Guid OrganizationUserId = Guid.Parse("00000000-0000-0000-0000-000000000013");

    public static Role[] Seed() =>
    [
        new() { Id = ProductOwnerId, Code = ProductOwner, Name = "مدیر محصول / خانه خالق" },
        new() { Id = EvaluatorId, Code = Evaluator, Name = "ارزیاب" },
        new() { Id = CompanyId, Code = Company, Name = "شرکت تأمین‌کننده" },
        new() { Id = StartupId, Code = Startup, Name = "استارتاپ مجری" },
        new() { Id = FinanceId, Code = Finance, Name = "کارشناس مالی ماه" },
        new() { Id = SupervisorId, Code = Supervisor, Name = "نهاد ناظر" },
        new() { Id = AuditorId, Code = Auditor, Name = "ممیز" },
        new() { Id = SystemAdminId, Code = SystemAdmin, Name = "مدیر سامانه" },
        new() { Id = CreativeHouseManagerId, Code = AccountRoleContract.CreativeHouseManager, Name = "مدیر خانه خلاق" },
        new() { Id = OrganizationManagerId, Code = AccountRoleContract.OrganizationManager, Name = "مدیر سازمان" },
        new() { Id = MoonInternalUserId, Code = AccountRoleContract.MoonInternalUser, Name = "کاربر داخلی ماه" },
        new() { Id = CreativeHouseUserId, Code = AccountRoleContract.CreativeHouseUser, Name = "کاربر داخلی خانه خلاق" },
        new() { Id = OrganizationUserId, Code = AccountRoleContract.OrganizationUser, Name = "کاربر داخلی سازمان" }
    ];
}
