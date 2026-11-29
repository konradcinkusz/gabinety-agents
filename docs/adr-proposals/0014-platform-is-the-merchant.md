# ADR-0014 (propozycja): sprzedawcą jest platforma, nie dostawca

- Status: **proponowana**, do potwierdzenia przez właściciela. **Zastępuje propozycję 0011** (Stripe Connect, osobne obciążenia i przelewy dla dostawców).
- Data: 2026-11-28.
- Zadanie: E-03 z `docs/agentic/PLAN.md`. Opis oparty na kodzie `main` po E-06 i na `docs/operations/PAYMENTS-AGENTS.md`.
- Buduje na: ADR-0013 (marketplace agentów AI).

## Kontekst

Propozycja 0011 zakładała marketplace konsultacji: klient płaci, a platforma po terminie przelewa pieniądze dostawcy (Stripe Connect, konta połączone, prowizja od pierwszego zakupu pary klient i dostawca). W modelu agentowym (ADR-0013) agenci są własnością właściciela platformy, a klient kupuje dostęp od platformy. Dostawca agenta nie jest stroną transakcji z klientem, więc nie ma komu wypłacać.

## Decyzja

Sprzedawcą jest platforma. Klient płaci platformie, na jej własne konto Stripe; zwroty (pełne i częściowe) zostają. Z aplikacji znika wszystko, co dzieliło pieniądze.

**Co się zmienia**
- Płatność: Stripe Checkout na koncie platformy (bez `transfer_group`, bez kont połączonych, bez przelewów). Webhook i zwroty bez zmian.
- Usunięte: wypłaty dla dostawców (`Payout`, `PayoutJob`, termin wypłaty), konta połączone (`PaymentAccount`, onboarding, strony `/panel-agenta/platnosci` i `/practitioner/payments`, warunek zakupu i kod błędu `practitioner_payments_not_ready`), prowizja (`Fees`, `FeeHook`, `FeeMinor`, `PayoutMinor`, wpisy księgi `PlatformFee`, `PractitionerPayout`, `PayoutReversal`, klucz `pair_key` księgi).
- Reklamacja: rozstrzygnięcie `release` zamyka reklamację bez zwrotu (nie ma czego wypłacać); `refund_full` i `refund_partial` zostają jako decyzje o zwrocie.
- Księga i eksport CSV: tylko `ClientCharge` i `Refund`.
- Zostaje: pary klient i agent liczone dla moderacji opinii (`pair-counts`, `/admin/podejrzane`), bo służą wykrywaniu wzajemnego podbijania ocen, nie prowizji.
- Rozliczenie z dostawcami agentów jest poza aplikacją (umowa z platformą agentów); aplikacja nie liczy już ich należności.

**Dlaczego.** Kod wypłat i prowizji obsługuje relację, której w tym produkcie nie ma; zostawiony przed pierwszą prawdziwą płatnością byłby ryzykiem (konta Connect, przelewy, dane wypłat) bez żadnej korzyści.

## Skutki

- Dane: migracja `E-03_DropPayouts` usuwa tabele `payouts` i `practitioner_payment_accounts`, kolumny `bookings.fee_minor`, `payout_minor`, `payout_due_at` i `ledger_entries.pair_key` oraz wiersze księgi usuniętych rodzajów i powiadomienia `PayoutSent`. **Usuwa dane** (jeszcze nie ma produkcji), `Down` odtwarza tylko schemat. Wdrożyć po kodzie, który już nie czyta tych kolumn.
- Interfejs: klient i admin tracą pola `fee` i `payout` widoku dostępu, trasy `/api/v1/me/payments/account*`, kod błędu i dwie strony płatności dostawcy (lista w opisie PR).
- Konfiguracja: klucze płatności klienta Stripe i webhooku zostają; Connect, transfery i uprawnienia klucza ograniczonego do Transfers, Accounts i Account Links nie są potrzebne.
- Stała prowizji (`Billing:FirstConsultationFeeBps`, sekcja 9 kontraktów) przestaje być czytana; nie dodano żadnej nowej stałej.

## Do konsultacji z księgowym i prawnikiem (nierozstrzygnięte)

To lista pytań, nie porady i nie decyzje; autor ich nie weryfikował.
- Podmiot sprzedający, faktury i VAT od sprzedaży dostępu cyfrowego konsumentom.
- Skutki podatkowe i prawne przyjmowania całości płatności przez platformę oraz rozliczeń z dostawcami agentów poza aplikacją.
- Regulamin i polityka prywatności (oznaczone `DO WERYFIKACJI PRAWNEJ`), w tym zdanie „Agenta udostępnia dostawca, a nie serwis”.
- Zasady reklamacji wobec konsumenta (okno `EndUtc + 72 h` jest decyzją produktową).
- Koszt operatora płatności przy zwrotach (Stripe zwykle nie zwraca opłat od obciążenia **[niezweryfikowane]**).
