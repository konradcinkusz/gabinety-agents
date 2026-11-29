# Co usunięto przed prawdziwymi płatnościami (E-03)

Zadanie E-03 z `docs/agentic/PLAN.md`, decyzja: [ADR proposal 0014](../adr-proposals/0014-platform-is-the-merchant.md) (zastępuje 0011). **Sprzedawcą jest platforma**: klient płaci platformie, nie ma wypłat dla dostawców, kont połączonych ani prowizji. Płatność działa jako płatność próbna w profilu `fake`; adapter Stripe płaci na konto platformy, ale **żadne żądanie nie dotarło do Stripe** (`PAYMENTS-GO-LIVE.md`).

## Co usunięto

- wypłaty: encja i tabela `Payout`, `PayoutJob`, `PayoutDueAt`, `PayoutMinor`, wpisy księgi `PractitionerPayout` i `PayoutReversal`, powiadomienie `PayoutSent`, `PayoutAsync` w `IPaymentProvider`;
- prowizja: `Fees`, `FeeHook` i `MoneyReopening`, `FeeMinor`, wpisy `PlatformFee`, kolumna `ledger_entries.pair_key`, stawka `Billing:FirstConsultationFeeBps`, `RefundPolicy.Settle` (zastąpione przez `RefundFor`: tylko kwota zwrotu);
- konta połączone: `PaymentAccount`, `PaymentAccountFeature` (`/api/v1/me/payments/account`, `.../onboarding`), `IConnectedAccountProvider`, onboarding w Stripe, `RequiresAgentAccount`, warunek zakupu i kod `practitioner_payments_not_ready`, strony `/panel-agenta/platnosci` i `/practitioner/payments`, `AgentSchedulingClient`, krok i baner płatności w panelu dostawcy;
- w adapterze Stripe: konta, linki, przelewy i `transfer_group`; płatność idzie na konto platformy;
- widoki: `fee` i `payout` w widoku dostępu, przykład prowizji na `/cennik`, rodzaje księgi prowizji i wypłaty w `/admin/ksiega`.

## Co zostaje

`IPaymentProvider` (płatność, zwrot, webhook), Mock w profilu `fake`, Stripe Checkout na koncie platformy, webhooki, zwroty pełne i częściowe, reklamacje i ich rozstrzyganie (`refund_full`, `refund_partial`, `release` jako zamknięcie reklamacji bez zwrotu), księga `ClientCharge` i `Refund` z eksportem CSV, reguła „pełny zwrot tylko przed pierwszym użyciem”, pary klient i agent dla moderacji opinii (`pair-counts`, `/admin/podejrzane`; klucz `pairKey` w ich odpowiedzi bez zmian).

## Do ustalenia przez właściciela (poza zakresem kodu)

Pytania, nie rozstrzygnięcia i nie porady prawne: podmiot sprzedający, faktury i podatek; skutki podatkowe i prawne przyjmowania płatności przez platformę (księgowy, prawnik); regulamin i polityka prywatności (`DO WERYFIKACJI PRAWNEJ`); warunki umowy z platformą agentów i rozliczenie z dostawcami poza aplikacją; zasady reklamacji wobec konsumenta; konto Stripe i tryb testowy według `PAYMENTS-GO-LIVE.md`.

## Migracja

`E-03_DropPayouts` (Booking) **usuwa dane**: tabele `payouts` i `practitioner_payment_accounts`, kolumny `bookings.fee_minor`, `payout_minor`, `payout_due_at`, `ledger_entries.pair_key`, wiersze księgi trzech usuniętych rodzajów i powiadomienia `PayoutSent`. `Down` odtwarza tylko puste tabele i kolumny. Kolejność: najpierw wdrożyć kod, który już ich nie czyta, potem migracja.
