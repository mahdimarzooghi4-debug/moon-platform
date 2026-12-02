using Moon.Platform.Api.Common.Messaging;

namespace Moon.Platform.Api.Modules.StartupRegistration;

public static class RegistrationSmsNotice
{
    public const string Submitted = "StartupRegistrationSmsSubmitted";
    public const string Approved = "StartupRegistrationSmsApproved";
    public const string ProjectSubmitted = "StartupProjectSubmittedSmsRequested";

    public static OutboxMessage CreateProjectSubmission(Guid versionId, string actorSubject, string correlationId) => new()
    {
        EventType = ProjectSubmitted,
        AggregateType = "project_version",
        AggregateId = versionId.ToString("D"),
        DeduplicationKey = $"{ProjectSubmitted}:{versionId:D}",
        PayloadJson = System.Text.Json.JsonSerializer.Serialize(actorSubject),
        CorrelationId = correlationId
    };

    public const string Rejected = "StartupRegistrationSmsRejected";

    public static OutboxMessage Create(Guid applicationId, string eventType, string aggregateType = "startup_application")
    {
        if (applicationId == Guid.Empty || eventType is not (Submitted or Approved or Rejected)
            || aggregateType is not ("startup_application" or "company_application")
            || (eventType == Rejected && aggregateType != "startup_application"))
            throw new ArgumentException("Invalid registration notice");
        return new OutboxMessage
        {
            EventType = eventType,
            AggregateType = aggregateType,
            AggregateId = applicationId.ToString("D"),
            DeduplicationKey = aggregateType == "startup_application"
                ? $"{eventType}:{applicationId:D}" : $"{eventType}:{aggregateType}:{applicationId:D}",
            PayloadJson = "{}",
            CorrelationId = applicationId.ToString("D")
        };
    }

    public static string? TemplateKey(string eventType) => eventType switch
    {
        Submitted => "ExternalServices:Sms:RegistrationSubmittedTemplateId",
        ProjectSubmitted => "ExternalServices:Sms:ProjectSubmittedTemplateId",
        Approved => "ExternalServices:Sms:RegistrationApprovedTemplateId",
        _ => null
    };
}
