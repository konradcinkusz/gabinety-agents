# Payments go-live: the owner's four steps (T-09.05, E-03)

What this is: the steps only the owner can do to turn the Stripe adapter from "built and tested against recorded shapes" into "taking real test payments". Choices and reasons: `docs/adr-proposals/0014-platform-is-the-merchant.md` (the platform is the seller: charges on the platform's own Stripe account, no Connect, no transfers; it supersedes 0011).
Do it first in **test mode** (Stripe's sandbox), then repeat in live mode with the live keys.

**Not proven by the build or by CI** (say this to anyone who asks whether payments "work"):

- **Real traffic to Stripe.** Every test uses a recorded-shape double or `stripe-mock`; no request has reached Stripe. The API version pinned in the adapter (`2026-11-18.endive`, from the OpenAPI spec) has not been exercised.
- **Real webhook delivery.** The signature scheme is implemented from the documented form and tested with generated signatures; no event has been signed by Stripe. The header name, the secret's form and the event payload shapes are confirmed by step 4 only.
- **BLIK.** It is requested (`allowed_payment_method_types`) and its delayed outcome is mapped (`checkout.session.async_payment_*`), but BLIK availability on the account, the six-digit code flow and the delayed-notification behaviour were never seen.
- **A refund of a charge**: not seen. `stripe-mock` (integration tier) shows the requests are well formed; it returns canned objects.
- **The legal and tax structure** of the platform as the seller and **Stripe's fees** on charges and refunds: questions for an accountant and a lawyer (ADR 0014), not settled here.

## The four steps

1. **Create the Stripe account** (stripe.com), country Poland, and stay in *test mode* (the dashboard toggle). Use this account for this product only: Booking answers `202 Retry-After` to events about sessions it does not know,
   so a second product on the same account would be retried by Stripe for days. In *Settings > Payments > Payment methods* enable **Cards** and **BLIK**. There is nothing to set up for Connect: charges are made on this account.
2. **Set the two secrets** in the GitHub environment `staging` (never in a chat or a file): `PAYMENTS_STRIPE_SECRET_KEY` = a secret key (`sk_test_...`) or, better, a restricted key (`rk_test_...`) with write access to Checkout Sessions and Refunds and
   read access to PaymentIntents (*Developers > API keys*); `PAYMENTS_STRIPE_WEBHOOK_SECRET` is created in step 3. They map to `Payments__Stripe__SecretKey` and
   `Payments__Stripe__WebhookSecret` on Booking (`deploy/secrets.map`; both required). `deploy/fly/booking.fly.toml` already says `Payments__Provider = "Stripe"`. Set `Site__BaseUrl` (the web app's public address) in the same file:
   Checkout returns to `{Site__BaseUrl}/bookings/{id}`.
3. **Register the webhook endpoint** (*Developers > Webhooks > Add endpoint*): URL `https://<booking-public-host>/webhooks/payments/stripe`; **API version `2026-11-18.endive`** (the one the adapter requests; pick it explicitly, do not leave the account default);
   events: `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `checkout.session.expired`, `refund.created`, `refund.updated`. Copy the endpoint's **signing secret** (`whsec_...`)
   into `PAYMENTS_STRIPE_WEBHOOK_SECRET`, then run the Deploy workflow (a tag). With the secrets in place the Booking host starts; without them it refuses to, naming the missing setting. If the API version above is not offered
   in the dashboard, stop and tell the developer: the adapter's version has to be changed together with the extracted spec (`scripts/stripe-openapi-extract.py`).
4. **Run the purchase journey** with a test client: (a) the client buys a package and pays with the test card `4242 4242 4242 4242`
   (and, separately, BLIK in test mode with Stripe's test code); the access becomes `Confirmed` and the webhook shows `Applied` in the dashboard (*Webhooks > the endpoint > events*: all `200`); (b) cancel an unused package: a refund appears in
   Stripe and the ledger `Refund` row follows; (c) make a claim and have an administrator resolve it with a partial refund: the refund and the ledger row follow. Record what you saw, including every difference from this document, in the PR or the decision log.

If a step fails, send the developer: the HTTP status and Stripe error `code` from the log line, and the event id from the dashboard. Never send a key, a signing secret or a customer's data.

## Rotating and switching

- Keys: RUNBOOK 5.4. Test to live: repeat steps 1 to 4 with the live-mode keys and a **new** webhook endpoint (live and test have different signing secrets).
- To stop taking payments quickly: unset nothing (the host would refuse to start); disable the package or the agent instead, or roll the Booking image back (DEPLOY section 3).
