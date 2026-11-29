import { expect, test } from "../harness/fixtures";
import { restoreClock } from "../harness/clock";
import { resetAndReseed } from "../harness/demo-data";
import { expectNoSeriousA11yViolations } from "../harness/a11y";
import { AdminDisputesPage, BookingDetailPage } from "../harness/pages-bookings";
import {
  actorContext, addDays, addOffering, bookAndPay, day, getBooking, ledgerDownload, ledgerRows, type LedgerRow, orderTask, publicProfile, registerDemoUser, uniqueDemoName,
} from "../harness/booking-support";

// J6 (SPEC 10, D-02): a claim ("reklamacja") is made on a used package, an administrator resolves it with a partial refund, the ledger CSV shows the entries.
// The platform is the seller (E-03): price 25000, refund 10000. The ledger has the client's charge and the refund and nothing else: no fee, no payout.
// A fresh client and an own 25000 five-task package make the figures independent of the seeded catalogue. The package has units left, so the
// auto-complete job never touches it while the claim is made; a claim is allowed on an active package until its end + 72 h (A-03), so no business time has to pass.
const PRICE = 25000, REFUND = 10000;

test.describe("J6 claim and partial refund", () => {
  test.describe.configure({ retries: 0 });
  let failed = false;

  // CI diagnostics: the list reporter prints failure details only at the very end of the run, so say why a test failed as it happens (assertion text only).
  test.afterEach(async ({}, testInfo) => {
    if (testInfo.status !== testInfo.expectedStatus) {
      failed = true;
      console.log(`[${testInfo.title}] ${(testInfo.error?.message ?? "failed").split("\n").slice(0, 12).join(" | ")}`);
    }
  });

  test.afterAll(async () => {
    test.setTimeout(11 * 60_000);
    await restoreClock();
    // Only on request (E2E_RESEED=1, README): CI runs on a fresh stack and a reseed is 1 to 6 minutes of its budget. Removes the fresh client, the extra offering and the booking.
    if (process.env.E2E_RESEED === "1" && !failed) await resetAndReseed();
  });

  test("claim, partial refund by the administrator, ledger CSV", async ({ page, context, browser, clock }) => {
    test.setTimeout(2 * 60_000);

    // set-up: the agent's provider adds a five-task package at 25000, a fresh client buys and pays it and orders one task
    const profile = await publicProfile("demo-dariusz-fikcyjny");
    const practitioner = await actorContext(browser, "demo-practitioner-4");
    const offeringId = await addOffering(practitioner.request, profile.offerings[0], PRICE, uniqueDemoName("j6").slice(5), 5);
    await practitioner.close();
    await registerDemoUser(context, uniqueDemoName("j6-client"));
    const now = new Date((await clock.read()).now);
    const b = await bookAndPay(context, { offeringId });
    expect((await getBooking(context, b.id)).price.amountMinor).toBe(PRICE);
    await orderTask(context, b.id, "Opisz granice modułów opisanego monolitu i miejsca do wydzielenia (j6).");

    // the client makes the claim in the UI
    const detail = new BookingDetailPage(page);
    await detail.goto(b.id);
    await expect(detail.value("Aktywny")).toBeVisible();
    await expect(detail.usage()).toHaveText("wykorzystano 1 z 5");
    await detail.openDispute("Agent działał inaczej, niż opisano, dane syntetyczne testu.");
    await expect(page.getByText("Reklamacja została zgłoszona.")).toBeVisible();
    await expect(detail.value("Reklamacja w toku")).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    expect((await getBooking(context, b.id)).status).toBe("Disputed");

    // the administrator resolves the claim with a partial refund of 100,00 zł in the UI
    const admin = await actorContext(browser, "demo-admin");
    try {
      const adminPage = await admin.newPage();
      const disputes = new AdminDisputesPage(adminPage);
      await disputes.goto();
      await expect(disputes.item(b.id)).toBeVisible();
      await expectNoSeriousA11yViolations(adminPage);
      await disputes.resolvePartially(b.id, "100,00", "Częściowy zwrot po sprawdzeniu zgłoszenia, test.");
      // the confirmation states the money in words before anything is saved (CONTRACTS 9.2). It names the refund; the kept amount only when the page
      // could read the price (it falls back to words without it), so the figures themselves are asserted below from Booking's state and the ledger.
      await expect(disputes.item(b.id)).toContainText("100,00");
      await disputes.confirmAndWait(b.id); // a resolved dispute leaves the open list

      // follow-up state: what Booking says
      const view = await getBooking(admin, b.id);
      expect(view.status).toBe("Resolved");
      expect(view.payment.status).toBe("PartiallyRefunded");
      expect(view.payment.refunded.amountMinor).toBe(REFUND);
      expect(view).not.toHaveProperty("fee"); // E-03: no fee and no payout in the view
      expect(view).not.toHaveProperty("payout");

      // the ledger CSV (T-04.08b): our booking's rows only, in a period that covers the moved clock
      const from = day(addDays(now, -1));
      const to = day(addDays(new Date((await clock.read()).now), 1));
      const r = await ledgerRows(admin, from, to, [b.id]);
      if (!("rows" in r)) throw new Error(`ledger answer: ${r.status} ${r.code}`);
      const rows: LedgerRow[] = r.rows;
      const byKind = Object.fromEntries(rows.map((x) => [x.kind, x.amountMinor]));
      expect(byKind).toEqual({ ClientCharge: PRICE, Refund: REFUND });
      expect(rows).toHaveLength(2); // one row each: no fee, no payout

      // the download route of the page (streams the same CSV to the browser): 200, text/csv, an attachment with the period in its name, the contract's header
      const dl = await ledgerDownload(admin, from, to);
      expect(dl.status, "ledger download route").toBe(200);
      expect(dl.contentType).toContain("text/csv");
      expect(dl.disposition).toContain(`attachment; filename="ledger-${from}-${to}.csv"`);
      expect(dl.header).toBe("booking_id,kind,amount_minor,currency,created_at");

      await adminPage.goto("/admin/ksiega");
      await expectNoSeriousA11yViolations(adminPage);
    } finally {
      await admin.close();
    }
  });
});
