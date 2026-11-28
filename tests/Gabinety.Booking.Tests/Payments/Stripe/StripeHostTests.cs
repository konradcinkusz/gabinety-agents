using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gabinety.Booking.Features.Accesses.Create;
using Gabinety.Booking.Features.Payments;
using Gabinety.Booking.Jobs.Base;
using Gabinety.Booking.Payments.Abstractions;
using Gabinety.Booking.Payments.Stripe;
using Gabinety.Contracts.Booking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using AccessStatus = Gabinety.Billing.AccessStatus;

namespace Gabinety.Booking.Tests.StripePayments;

/// <summary>
/// The whole Booking path with the real Stripe adapter over a recorded-shape double of the Stripe API: booking creation, signed webhooks, refunds (T-09.05; E-03: the platform is the seller, no payouts, no connected accounts). What this does NOT show is traffic to Stripe itself: see docs/operations/PAYMENTS-GO-LIVE.md.
/// </summary>
public sealed class StripeHostTests : IDisposable
{
    readonly Handler stripe;
    readonly CreateHost h;
    const string Client = "demo-client-1";
    // The InMemory database is shared by name inside one process: every test gets its own session and event ids, so tests cannot see each other's rows.
    readonly string tag = Guid.NewGuid().ToString("N")[..12];
    readonly string session;

    string Load(string fixture) => Fx.Load(fixture).Replace(Fx.SessionId, session).Replace("evt_1Qx0", $"evt_{tag}_");

    public StripeHostTests()
    {
        session = "cs_test_" + tag;
        stripe = new Handler()
            .On(HttpMethod.Post, "/v1/checkout/sessions", Load("response.checkout.session.create"))
            .On(HttpMethod.Get, $"/v1/checkout/sessions/{session}", Load("response.checkout.session.retrieve.paid.expanded"))
            .On(HttpMethod.Post, "/v1/refunds", Load("response.refund"));
        h = new CreateHost { MeetingUrl = "https://meet.demo.invalid/room-1" };
        h.Settings["Payments:Provider"] = "Stripe";
        h.Settings["Payments:Stripe:SecretKey"] = Fx.SecretKey;
        h.Settings["Payments:Stripe:WebhookSecret"] = Fx.WebhookSecret;
        h.Settings["Jobs:Enabled"] = "false";
        h.Configure = s =>
        {
            s.RemoveAll<IPaymentProvider>();
            s.AddSingleton<IPaymentProvider>(sp => Fx.Provider(stripe, h.Clock));
        };
    }

    public void Dispose() => h.Dispose();

    async Task<Guid> NewAccess(string start = "2026-11-18T10:00:00Z")
    {
        var (id, paymentId) = await Pay.CreateAccess(h, Client, start);
        Assert.Equal(session, paymentId);
        return id;
    }

    async Task<HttpResponseMessage> Webhook(string json, string? header = null, DateTimeOffset? signedAt = null)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/payments/stripe") { Content = new ByteArrayContent(body) };
        req.Content.Headers.ContentType = new("application/json");
        req.Headers.TryAddWithoutValidation("Stripe-Signature", header ?? Fx.Sign(body, signedAt ?? h.Clock.GetUtcNow()));
        return await h.CreateClient().SendAsync(req);
    }

    async Task<string> Outcome(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString()!;
    Task<AccessStatus> StatusOf(Guid id) => h.Query(db => db.Accesses.Where(b => b.Id == id).Select(b => b.Status).SingleAsync());

    // ---- booking creation ----

    [Fact]
    public async Task The_access_is_created_with_a_Stripe_checkout_and_a_payment_row_for_the_session()
    {
        var id = await NewAccess();
        var p = await h.Query(db => db.Payments.AsNoTracking().SingleAsync(x => x.AccessId == id));
        Assert.Equal("Stripe", p.Provider);
        Assert.Equal(session, p.ProviderPaymentId);
        Assert.Equal(10000, p.AmountMinor);
        Assert.Equal(AccessStatus.PendingPayment, await StatusOf(id));
    }

    // ---- webhook ----

    [Fact]
    public async Task A_signed_paid_session_confirms_the_access_once_and_a_redelivery_changes_nothing()
    {
        var id = await NewAccess();
        var paid = Load("event.checkout.session.completed.paid");

        var first = await Webhook(paid);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Applied", await Outcome(first));
        Assert.Equal(AccessStatus.Confirmed, await StatusOf(id));
        Assert.Equal("Duplicate", await Outcome(await Webhook(paid)));
        Assert.Single(await h.Query(db => db.LedgerEntries.AsNoTracking().Where(l => l.AccessId == id && l.Kind == LedgerKind.ClientCharge).ToListAsync()));
    }

    [Fact]
    public async Task An_altered_body_a_wrong_secret_and_a_stale_timestamp_are_401_and_change_nothing_and_the_alert_names_the_event_id_only()
    {
        var id = await NewAccess();
        var paid = Load("event.checkout.session.completed.paid");
        var altered = paid.Replace("\"amount_total\": 10000", "\"amount_total\": 1");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(altered, Fx.Sign(Encoding.UTF8.GetBytes(paid), h.Clock.GetUtcNow()))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(paid, Fx.Sign(Encoding.UTF8.GetBytes(paid), h.Clock.GetUtcNow(), "whsec_other"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(paid, signedAt: h.Clock.GetUtcNow() - TimeSpan.FromMinutes(6))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(paid, "")).StatusCode);
        Assert.Equal(AccessStatus.PendingPayment, await StatusOf(id));
        Assert.Contains(h.Logs.Entries, e => e.EventId == PaymentWebhookFeature.SignatureFailedEventId && e.Level == LogLevel.Error && e.Line.Contains($"evt_{tag}_Paid"));
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains(Fx.WebhookSecret) || l.Contains(Fx.SecretKey));
    }

    [Fact]
    public async Task A_paid_event_for_another_amount_or_currency_is_Rejected_with_an_alert_and_the_access_stays_unpaid()
    {
        var id = await NewAccess();
        var cheap = Load("event.checkout.session.completed.paid").Replace("\"amount_total\": 10000", "\"amount_total\": 9999");
        Assert.Equal("Rejected", await Outcome(await Webhook(cheap)));
        var euro = Load("event.checkout.session.async_payment_succeeded").Replace("\"currency\": \"pln\"", "\"currency\": \"eur\"");
        Assert.Equal("Rejected", await Outcome(await Webhook(euro)));
        Assert.Equal(AccessStatus.PendingPayment, await StatusOf(id));
        Assert.Contains(h.Logs.Lines, l => l.Contains("ALERT payment amount or currency mismatch"));
    }

    [Theory]
    [InlineData("event.checkout.session.completed.unpaid")]
    [InlineData("event.payment_intent.succeeded")]
    public async Task An_event_Access_does_not_use_is_acknowledged_and_recorded_as_Ignored(string fixture)
    {
        var id = await NewAccess();
        var r = await Webhook(Load(fixture));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Ignored", await Outcome(r));
        Assert.Equal(AccessStatus.PendingPayment, await StatusOf(id));
        Assert.Equal(WebhookOutcome.Ignored, (await h.Query(db => db.WebhookEvents.AsNoTracking().SingleAsync(e => e.Provider == "Stripe" && e.EventId.StartsWith($"evt_{tag}_")))).Outcome);
    }

    [Fact]
    public async Task An_expired_session_expires_the_access_and_an_event_for_a_session_nobody_knows_is_retried_later()
    {
        var id = await NewAccess();
        var unknown = Load("event.checkout.session.expired").Replace(session, "cs_test_unknown");
        var later = await Webhook(unknown);
        Assert.Equal(HttpStatusCode.Accepted, later.StatusCode);
        Assert.True(later.Headers.Contains("Retry-After"));

        Assert.Equal("Applied", await Outcome(await Webhook(Load("event.checkout.session.expired"))));
        Assert.Equal(AccessStatus.Expired, await StatusOf(id));
    }

    [Fact]
    public async Task A_payment_after_the_hold_ran_out_is_refunded_in_full_with_a_stable_key()
    {
        var id = await NewAccess();
        h.Clock.Advance(TimeSpan.FromMinutes(11)); // the hold is 10 minutes
        Assert.Equal("Applied", await Outcome(await Webhook(Load("event.checkout.session.completed.paid"))));

        Assert.Equal(AccessStatus.Expired, await StatusOf(id));
        var refund = Assert.Single(stripe.Requests, r => r.PathAndQuery == "/v1/refunds");
        Assert.Equal("10000", refund.Form["amount"]);
        Assert.StartsWith("late:", refund.Headers["Idempotency-Key"]);
        Assert.Equal(PaymentStatus.Refunded, (await h.Query(db => db.Payments.AsNoTracking().SingleAsync(p => p.AccessId == id))).Status);
    }

    [Fact]
    public async Task A_webhook_for_another_provider_name_is_404_and_simulate_is_403_with_a_real_provider()
    {
        await NewAccess();
        var r = await h.CreateClient().PostAsync("/webhooks/payments/mock", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var sim = await Pay.Simulate(h.ClientFor(Client), Guid.NewGuid(), "succeeded");
        Assert.Equal(HttpStatusCode.Forbidden, sim.StatusCode);
    }

    // ---- refunds: asked of Stripe, written to the ledger when Stripe confirms ----

    [Fact]
    public async Task An_early_client_cancel_asks_Stripe_for_the_refund_and_the_ledger_row_waits_for_the_refund_webhook()
    {
        var id = await NewAccess();
        Assert.Equal("Applied", await Outcome(await Webhook(Load("event.checkout.session.completed.paid"))));
        // A package starts at purchase, so the 24 h rule would call every cancel late. The rule is replaced in A-03; until then the booking is moved ahead to keep this test on the early path.
        await h.Seed(db => { var b = db.Accesses.Single(x => x.Id == id); b.StartUtc = b.StartUtc.AddDays(3); b.EndUtc = b.EndUtc.AddDays(3); });

        var cancel = await Life.Cancel(h, id, Client);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(AccessStatus.CancelledByClient, await StatusOf(id));
        var refund = Assert.Single(stripe.Requests, r => r.PathAndQuery == "/v1/refunds");
        Assert.Equal($"refund:{id:N}:ClientCancelledEarly", refund.Headers["Idempotency-Key"]);
        Assert.Equal("pi_3Qx0demo", refund.Form["payment_intent"]);
        Assert.Empty(await h.Query(db => db.LedgerEntries.AsNoTracking().Where(l => l.AccessId == id && l.Kind == LedgerKind.Refund).ToListAsync())); // not before Stripe confirms

        Assert.Equal("Applied", await Outcome(await Webhook(Load("event.refund.created.succeeded"))));
        Assert.Equal("Ignored", await Outcome(await Webhook(Load("event.refund.updated.succeeded")))); // the second event of the same refund adds nothing
        Assert.Single(await h.Query(db => db.LedgerEntries.AsNoTracking().Where(l => l.AccessId == id && l.Kind == LedgerKind.Refund).ToListAsync()));
        Assert.Equal(PaymentStatus.Refunded, (await h.Query(db => db.Payments.AsNoTracking().SingleAsync(p => p.AccessId == id))).Status);
    }
}
