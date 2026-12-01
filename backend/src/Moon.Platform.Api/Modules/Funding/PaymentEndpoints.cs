using System.Globalization;
using System.Text;

namespace Moon.Platform.Api.Modules.Funding;

public static class PaymentEndpoints
{
    private const int MaxWebhookPayloadBytes = 256 * 1024;

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/commitments/{commitmentId:guid}/payment-intents", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/payments/webhook", async Task<IResult> (
            HttpContext context,
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            if (context.Request.ContentLength is > MaxWebhookPayloadBytes)
            {
                return Error(
                    context,
                    StatusCodes.Status413PayloadTooLarge,
                    "payment_webhook_payload_too_large",
                    "Webhook payload exceeds the accepted size.");
            }

            if (!TryGetRequiredHeader(context, "X-Payment-Event-Id", out var eventId)
                || !TryGetRequiredHeader(context, "X-Payment-Timestamp", out var timestampValue)
                || !TryGetRequiredHeader(context, "X-Payment-Signature", out var signature)
                || !TryGetRequiredHeader(context, "X-Payment-Payload-Version", out var payloadVersion))
            {
                return Error(
                    context,
                    StatusCodes.Status400BadRequest,
                    "payment_webhook_headers_missing",
                    "Webhook event id, timestamp, signature, and payload version headers are required.");
            }

            if (!TryParseTimestamp(timestampValue!, out var timestampUtc))
            {
                return Error(
                    context,
                    StatusCodes.Status400BadRequest,
                    "payment_webhook_timestamp_invalid",
                    "Webhook timestamp must be ISO-8601 or Unix epoch seconds.");
            }

            using var reader = new StreamReader(
                context.Request.Body,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false,
                leaveOpen: true);
            var payload = await reader.ReadToEndAsync(cancellationToken);
            if (Encoding.UTF8.GetByteCount(payload) > MaxWebhookPayloadBytes)
            {
                return Error(
                    context,
                    StatusCodes.Status413PayloadTooLarge,
                    "payment_webhook_payload_too_large",
                    "Webhook payload exceeds the accepted size.");
            }

            var result = await paymentService.HandleWebhookAsync(
                eventId!,
                timestampUtc,
                signature!,
                payloadVersion!,
                payload,
                context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);

            if (result.Succeeded)
            {
                return result.Replayed
                    ? Results.Ok(new { payment_id = result.PaymentId, replayed = true })
                    : Results.Accepted(value: new { payment_id = result.PaymentId, replayed = false });
            }

            return result.ErrorCode switch
            {
                "payment_not_configured" => Error(context, StatusCodes.Status503ServiceUnavailable, result.ErrorCode!, result.ErrorMessage!),
                "payment_webhook_payment_not_found" => Error(context, StatusCodes.Status404NotFound, result.ErrorCode!, result.ErrorMessage!),
                "payment_webhook_replay_conflict" => Error(context, StatusCodes.Status409Conflict, result.ErrorCode!, result.ErrorMessage!),
                "payment_webhook_signature_invalid" => Error(context, StatusCodes.Status401Unauthorized, result.ErrorCode!, result.ErrorMessage!),
                _ => Error(context, StatusCodes.Status400BadRequest, result.ErrorCode!, result.ErrorMessage!)
            };
        }).AllowAnonymous();

        endpoints.MapPost("/api/v1/payments/{paymentId:guid}/verify", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization(PaymentPolicies.Finance);

        endpoints.MapPost("/api/v1/payments/{paymentId:guid}/reconcile", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization(PaymentPolicies.Finance);

        return endpoints;
    }

    private static bool TryGetRequiredHeader(HttpContext context, string name, out string? value)
    {
        if (context.Request.Headers.TryGetValue(name, out var values)
            && !string.IsNullOrWhiteSpace(values.ToString()))
        {
            value = values.ToString();
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseTimestamp(string value, out DateTimeOffset timestamp)
    {
        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out timestamp))
        {
            return true;
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epochSeconds))
        {
            try
            {
                timestamp = DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }

        timestamp = default;
        return false;
    }

    private static IResult Error(HttpContext context, int status, string code, string message) =>
        Results.Json(
            new { code, message, correlation_id = context.TraceIdentifier },
            statusCode: status);

}
