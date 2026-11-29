using System.Globalization;
using System.Text.Json;
using Gabinety.Booking.Payments.Abstractions;

namespace Gabinety.Booking.Payments.Stripe;

/// <summary>
/// <c>Payments:Provider=Stripe</c> (ADR proposal 0014): the platform is the seller, so every charge is made on the platform's own Stripe account (no Connect, no destination, no transfer).
/// <list type="bullet">
/// <item><see cref="CreateCheckoutAsync"/>: a hosted Checkout Session in <c>payment</c> mode (card and BLIK, PLN). The session id is the provider payment id.</item>
/// <item><see cref="RefundAsync"/>: a refund of the session's PaymentIntent, full or partial, to the client.</item>
/// </list>
/// Every write has the caller's idempotency key. Network calls carry the caller's cancellation token (the 10 s budget of SPEC 5.1 is the caller's). No log line is written here.
/// </summary>
internal sealed class StripePaymentProvider(StripeApi api, string webhookSecret, TimeProvider time) : IPaymentProvider
{
    public const string ProviderName = "Stripe";
    /// <summary>Stripe's minimum for a Checkout Session's life is 30 minutes; the booking hold is 10, and a payment after the hold is refunded by the handler.</summary>
    static readonly TimeSpan SessionLife = TimeSpan.FromMinutes(35);
    const int MaxProductNameLength = 200;

    public string Name => ProviderName;
    public string SignatureHeader => "Stripe-Signature";
    public bool WebhookSecretConfigured => !string.IsNullOrEmpty(webhookSecret);

    public async Task<CheckoutResult> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct)
    {
        if (!string.Equals(request.Currency, "PLN", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Only PLN is supported.", nameof(request));
        if (request.AmountMinor <= 0) throw new ArgumentOutOfRangeException(nameof(request), "The amount must be positive.");
        var access = request.AccessId.ToString("D");
        var name = request.Description.Length > MaxProductNameLength ? request.Description[..MaxProductNameLength] : request.Description;
        var form = new StripeForm()
            .Add("mode", "payment")
            .Add("success_url", request.SuccessUrl)
            .Add("cancel_url", request.SuccessUrl)
            .Add("client_reference_id", access)
            .Add("locale", "pl")
            .Add("expires_at", (time.GetUtcNow() + SessionLife).ToUnixTimeSeconds())
            .Add("allowed_payment_method_types[0]", "card")
            .Add("allowed_payment_method_types[1]", "blik")
            .Add("line_items[0][quantity]", 1)
            .Add("line_items[0][price_data][currency]", "pln")
            .Add("line_items[0][price_data][unit_amount]", request.AmountMinor)
            .Add("line_items[0][price_data][product_data][name]", name)
            .Add("metadata[booking_id]", access)
            .Add("payment_intent_data[metadata][booking_id]", access);
        var session = await api.PostAsync("/v1/checkout/sessions", form, $"checkout:{request.AccessId:N}", ct);
        var id = Required(session, "id");
        return new CheckoutResult(id, Required(session, "url"));
    }

    public async Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken ct)
    {
        var intent = await PaymentIntentOfAsync(request.ProviderPaymentId, ct)
            ?? throw new InvalidOperationException("The checkout has no payment to refund yet.");
        return new RefundResult(await PostRefundAsync(intent, request.AmountMinor, request.ProviderPaymentId, request.IdempotencyKey, ct));
    }

    /// <summary>The refund call itself (the integration tier drives it against stripe-mock with ids of its own).</summary>
    internal async Task<string> PostRefundAsync(string paymentIntent, long amountMinor, string sourcePaymentId, string idempotencyKey, CancellationToken ct)
    {
        var form = new StripeForm()
            .Add("payment_intent", paymentIntent)
            .Add("amount", amountMinor)
            .Add($"metadata[{StripeEventMapper.RefundSourceMetadataKey}]", sourcePaymentId); // lets the refund webhook find the payment again
        return Required(await api.PostAsync("/v1/refunds", form, idempotencyKey, ct), "id");
    }

    public WebhookEvent? VerifyWebhook(ReadOnlySpan<byte> rawBody, string? signatureHeader) =>
        StripeWebhook.IsValid(rawBody, signatureHeader, webhookSecret, time.GetUtcNow()) ? StripeEventMapper.Map(rawBody) : null;

    // --- helpers ---

    /// <summary>The PaymentIntent of a paid session: null while the session has none. The session id is what Booking stores.</summary>
    async Task<string?> PaymentIntentOfAsync(string sessionId, CancellationToken ct)
    {
        var session = await api.GetAsync($"/v1/checkout/sessions/{Uri.EscapeDataString(sessionId)}", null, ct);
        if (!session.TryGetProperty("payment_intent", out var pi)) return null;
        return pi.ValueKind switch { JsonValueKind.String => pi.GetString(), JsonValueKind.Object => Str(pi, "id"), _ => null }; // an id, or the object when expanded
    }

    static string Required(JsonElement e, string name) =>
        Str(e, name) is { Length: > 0 } s ? s : throw new PaymentProviderException(200, "missing_" + name);

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
