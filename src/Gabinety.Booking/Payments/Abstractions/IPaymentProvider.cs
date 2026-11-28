namespace Gabinety.Booking.Payments.Abstractions;

/// <summary>What the provider needs to open a checkout for one booking. The platform is the seller (E-03, ADR proposal 0014): the charge is made on the platform's own account.</summary>
public sealed record CheckoutRequest(Guid AccessId, long AmountMinor, string Currency, string Description, string SuccessUrl);
public sealed record CheckoutResult(string ProviderPaymentId, string CheckoutUrl);
public sealed record RefundRequest(string ProviderPaymentId, long AmountMinor, string IdempotencyKey);
public sealed record RefundResult(string ProviderRefundId);

public enum WebhookEventKind { PaymentSucceeded, PaymentFailed, RefundSucceeded, Unknown }

public sealed record WebhookEvent(string EventId, WebhookEventKind Kind, string? ProviderPaymentId, long? AmountMinor, string? Currency);

/// <summary>
/// The payment abstraction (SPEC 6.2, P11). One adapter per vendor; <c>Mock</c> is the default and needs no credentials.
/// A real adapter makes network calls (10 s budget, SPEC 5.1): callers must never hold a database lock across one.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    /// <summary>The request header that carries the webhook signature.</summary>
    string SignatureHeader => "X-Payment-Signature";
    /// <summary>True when the adapter itself holds the webhook secret (it refuses to start without one), so the host need not look for <c>Payments:WebhookSecret</c>.</summary>
    bool WebhookSecretConfigured => false;
    Task<CheckoutResult> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct);
    Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken ct);
    /// <summary>Null when the signature is invalid. A real adapter verifies over the RAW body in constant time.</summary>
    WebhookEvent? VerifyWebhook(ReadOnlySpan<byte> rawBody, string? signatureHeader);
}

/// <summary><c>Site:BaseUrl</c> (default http://localhost:3000) without a trailing slash.</summary>
public static class SiteUrl
{
    public static string From(Microsoft.Extensions.Configuration.IConfiguration config) =>
        (string.IsNullOrWhiteSpace(config["Site:BaseUrl"]) ? "http://localhost:3000" : config["Site:BaseUrl"]!).TrimEnd('/');
}

/// <summary>A provider call that the provider answered with an error (4xx or 5xx). Carries the status and the provider's error code only, never a message that could hold user text.</summary>
public sealed class PaymentProviderException(int status, string? code) : Exception($"The payment provider answered HTTP {status}" + (code is null ? "" : $" ({code})"))
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
}
