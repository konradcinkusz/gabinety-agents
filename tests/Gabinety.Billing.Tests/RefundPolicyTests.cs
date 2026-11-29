using Gabinety.Billing;

namespace Gabinety.Billing.Tests;

public class RefundPolicyTests
{
    private static readonly DateTimeOffset Start = new(2030, 1, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Exactly_24h_before_start_is_full_refund()
        => Assert.Equal(MoneyEvent.ClientCancelledEarly,
            RefundPolicy.ForClientCancellation(Start, Start.AddHours(-24)));

    [Fact]
    public void One_second_later_is_no_refund()
        => Assert.Equal(MoneyEvent.ClientCancelledLate,
            RefundPolicy.ForClientCancellation(Start, Start.AddHours(-24).AddSeconds(1)));

    [Fact]
    public void Long_before_is_full_refund_and_after_start_is_late()
    {
        Assert.Equal(MoneyEvent.ClientCancelledEarly, RefundPolicy.ForClientCancellation(Start, Start.AddDays(-30)));
        Assert.Equal(MoneyEvent.ClientCancelledLate, RefundPolicy.ForClientCancellation(Start, Start.AddHours(1)));
    }

    private static readonly Money Price = Money.Pln(25000);

    [Theory]
    [InlineData(MoneyEvent.ClientCancelledEarly, 25000)]
    [InlineData(MoneyEvent.ClientCancelledLate, 0)]
    [InlineData(MoneyEvent.PractitionerCancelled, 25000)]
    [InlineData(MoneyEvent.HoldExpiredPaymentSucceeded, 25000)]
    [InlineData(MoneyEvent.CompletedNoDispute, 0)]
    [InlineData(MoneyEvent.ClientNoShow, 0)]
    [InlineData(MoneyEvent.DisputeRelease, 0)]
    [InlineData(MoneyEvent.DisputeRefundFull, 25000)]
    public void Table_9_2_rows(MoneyEvent e, long refund) => Assert.Equal(refund, RefundPolicy.RefundFor(e, Price).Minor);

    [Fact]
    public void Dispute_refund_partial_row() => Assert.Equal(5000, RefundPolicy.RefundFor(MoneyEvent.DisputeRefundPartial, Price, Money.Pln(5000)).Minor);

    [Fact]
    public void Partial_requires_refund_and_others_forbid_it()
    {
        Assert.Throws<ArgumentException>(() => RefundPolicy.RefundFor(MoneyEvent.DisputeRefundPartial, Price));
        Assert.Throws<ArgumentException>(() => RefundPolicy.RefundFor(MoneyEvent.DisputeRelease, Price, Money.Pln(1)));
    }

    [Fact]
    public void A_partial_refund_is_within_the_price()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RefundPolicy.RefundFor(MoneyEvent.DisputeRefundPartial, Price, Money.Pln(25001)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RefundPolicy.RefundFor(MoneyEvent.DisputeRefundPartial, Price, Money.Pln(-1)));
    }

    [Fact]
    public void Every_money_event_is_covered()
    {
        foreach (var e in Enum.GetValues<MoneyEvent>())
            RefundPolicy.RefundFor(e, Price, e == MoneyEvent.DisputeRefundPartial ? Money.Pln(1) : null);
    }
}
