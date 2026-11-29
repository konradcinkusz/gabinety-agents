using System.Net;
using Gabinety.Booking.Payments.Abstractions;
using Gabinety.Booking.Payments.Stripe;

namespace Gabinety.Booking.Tests.StripePayments;

/// <summary>What the adapter sends to Stripe (bodies, headers, idempotency keys) and how it reads the answers, against the recorded response shapes.</summary>
public class StripeAdapterTests
{
    static readonly Guid Access = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    static Handler Stripe() => new Handler()
        .On(HttpMethod.Post, "/v1/checkout/sessions", Fx.Load("response.checkout.session.create"))
        .On(HttpMethod.Get, $"/v1/checkout/sessions/{Fx.SessionId}", Fx.Load("response.checkout.session.retrieve.paid"))
        .On(HttpMethod.Post, "/v1/refunds", Fx.Load("response.refund"));

    static CheckoutRequest Checkout(long amount = 10000, string currency = "PLN", string title = "demo-offering") =>
        new(Access, amount, currency, title, "https://demo.invalid/bookings/" + Access);

    // ---- checkout ----

    [Fact]
    public async Task Checkout_posts_a_payment_mode_session_in_zloty_with_the_access_the_idempotency_key_and_the_documented_headers()
    {
        var h = Stripe();
        var r = await Fx.Provider(h).CreateCheckoutAsync(Checkout(), default);

        Assert.Equal(Fx.SessionId, r.ProviderPaymentId);
        Assert.StartsWith("https://checkout.stripe.com/", r.CheckoutUrl);
        var q = Assert.Single(h.Requests);
        Assert.Equal(HttpMethod.Post, q.Method);
        Assert.Equal($"checkout:{Access:N}", q.Headers["Idempotency-Key"]); // stable per booking: a retry is the same session
        Assert.Equal($"Bearer {Fx.SecretKey}", q.Headers["Authorization"]);
        Assert.Equal(StripeApi.ApiVersion, q.Headers["Stripe-Version"]);
        Assert.Equal("payment", q.Form["mode"]);
        Assert.Equal("10000", q.Form["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("pln", q.Form["line_items[0][price_data][currency]"]);
        Assert.Equal("1", q.Form["line_items[0][quantity]"]);
        Assert.Equal(Access.ToString(), q.Form["client_reference_id"]);
        Assert.Equal(Access.ToString(), q.Form["metadata[booking_id]"]);
        Assert.Equal(Access.ToString(), q.Form["payment_intent_data[metadata][booking_id]"]);
        Assert.DoesNotContain(q.Form.Keys, k => k.Contains("transfer_group")); // no transfers: the platform is the seller
        Assert.Equal("card", q.Form["allowed_payment_method_types[0]"]);
        Assert.Equal("blik", q.Form["allowed_payment_method_types[1]"]);
        Assert.Equal((Fx.Now + TimeSpan.FromMinutes(35)).ToUnixTimeSeconds().ToString(), q.Form["expires_at"]); // Stripe's minimum life is 30 minutes
        Assert.Equal($"https://demo.invalid/bookings/{Access}", q.Form["success_url"]);
    }

    [Fact]
    public async Task Checkout_does_not_ask_for_a_destination_or_a_fee_the_charge_stays_on_the_platform_account()
    {
        var h = Stripe();
        await Fx.Provider(h).CreateCheckoutAsync(Checkout(), default);
        Assert.DoesNotContain(h.Requests[0].Form.Keys, k => k.Contains("transfer_data") || k.Contains("application_fee") || k.Contains("on_behalf_of"));
    }

    [Theory]
    [InlineData("EUR")]
    [InlineData("USD")]
    public async Task Only_zloty_is_charged(string currency) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Fx.Provider(Stripe()).CreateCheckoutAsync(Checkout(currency: currency), default));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_non_positive_amount_is_never_sent(long amount)
    {
        var h = Stripe();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Fx.Provider(h).CreateCheckoutAsync(Checkout(amount), default));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task A_long_package_title_is_cut_to_what_the_product_name_allows_and_form_characters_survive_encoding()
    {
        var h = Stripe();
        await Fx.Provider(h).CreateCheckoutAsync(Checkout(title: "A&B=C+ć " + new string('x', 400)), default);
        var name = h.Requests[0].Form["line_items[0][price_data][product_data][name]"];
        Assert.Equal(200, name.Length);
        Assert.StartsWith("A&B=C+ć ", name);
    }

    // ---- refund ----

    [Fact]
    public async Task A_refund_finds_the_payment_intent_of_the_session_and_carries_the_callers_key_the_amount_and_the_payment_for_the_webhook()
    {
        var h = Stripe();
        var r = await Fx.Provider(h).RefundAsync(new RefundRequest(Fx.SessionId, 10000, $"refund:{Access:N}:ClientCancelledEarly"), default);

        Assert.Equal("re_3Qx0demo", r.ProviderRefundId);
        Assert.Equal(HttpMethod.Get, h.Requests[0].Method);
        var q = h.Requests[1];
        Assert.Equal($"refund:{Access:N}:ClientCancelledEarly", q.Headers["Idempotency-Key"]);
        Assert.Equal("pi_3Qx0demo", q.Form["payment_intent"]);
        Assert.Equal("10000", q.Form["amount"]);
        Assert.Equal(Fx.SessionId, q.Form["metadata[provider_payment_id]"]);
        // nothing is ever transferred (the platform is the seller), so there is no transfer to reverse and no application fee to give back
        Assert.DoesNotContain(q.Form.Keys, k => k is "reverse_transfer" or "refund_application_fee");
    }

    [Fact]
    public async Task A_refund_of_an_unpaid_session_fails_instead_of_refunding_something_else()
    {
        var h = Stripe().On(HttpMethod.Get, $"/v1/checkout/sessions/{Fx.SessionId}", Fx.Load("response.checkout.session.retrieve.unpaid"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Fx.Provider(h).RefundAsync(new RefundRequest(Fx.SessionId, 1, "k"), default));
        Assert.DoesNotContain(h.Requests, r => r.Method == HttpMethod.Post);
    }

    // ---- every write has a key; errors carry no message ----

    [Fact]
    public async Task Every_write_call_the_adapter_makes_carries_an_idempotency_key()
    {
        var h = Stripe().On(HttpMethod.Get, $"/v1/checkout/sessions/{Fx.SessionId}", Fx.Load("response.checkout.session.retrieve.paid.expanded"));
        var p = Fx.Provider(h);
        await p.CreateCheckoutAsync(Checkout(), default);
        await p.RefundAsync(new RefundRequest(Fx.SessionId, 1, "refund:k"), default);
        var writes = h.Requests.Where(r => r.Method == HttpMethod.Post).ToList();
        Assert.Equal(2, writes.Count);
        Assert.All(writes, w => Assert.False(string.IsNullOrWhiteSpace(w.Headers["Idempotency-Key"]), w.PathAndQuery));
        Assert.All(h.Requests.Where(r => r.Method == HttpMethod.Get), r => Assert.False(r.Headers.ContainsKey("Idempotency-Key")));
    }

    [Fact]
    public async Task A_Stripe_error_becomes_an_exception_with_the_status_and_the_code_and_never_the_message()
    {
        var h = Stripe().On(HttpMethod.Post, "/v1/refunds", Fx.Load("response.error.resource_missing"), HttpStatusCode.NotFound)
                        .On(HttpMethod.Get, $"/v1/checkout/sessions/{Fx.SessionId}", Fx.Load("response.checkout.session.retrieve.paid"));
        var e = await Assert.ThrowsAsync<PaymentProviderException>(() => Fx.Provider(h).RefundAsync(new RefundRequest(Fx.SessionId, 1, "k"), default));
        Assert.Equal(404, e.Status);
        Assert.Equal("resource_missing", e.Code);
        Assert.DoesNotContain("user text", e.Message);
        Assert.DoesNotContain(Fx.SecretKey, e.ToString());
    }

    [Fact]
    public async Task An_unreadable_success_body_is_an_error_not_a_null_result()
    {
        var h = new Handler().On(HttpMethod.Post, "/v1/checkout/sessions", "<html>gateway</html>");
        await Assert.ThrowsAsync<PaymentProviderException>(() => Fx.Provider(h).CreateCheckoutAsync(Checkout(), default));
    }

    [Fact]
    public async Task A_response_without_the_id_is_an_error()
    {
        var h = new Handler().On(HttpMethod.Post, "/v1/checkout/sessions", "{\"object\":\"checkout.session\"}");
        await Assert.ThrowsAsync<PaymentProviderException>(() => Fx.Provider(h).CreateCheckoutAsync(Checkout(), default));
    }

    [Fact]
    public async Task A_cancelled_call_is_cancelled_the_budget_of_the_caller_reaches_the_request()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Fx.Provider(Stripe()).CreateCheckoutAsync(Checkout(), cts.Token));
    }

    [Fact]
    public void The_adapter_declares_what_the_host_needs_to_know_about_it()
    {
        var p = Fx.Provider(new Handler());
        Assert.Equal("Stripe", p.Name);
        Assert.True(p.WebhookSecretConfigured);
    }
}
