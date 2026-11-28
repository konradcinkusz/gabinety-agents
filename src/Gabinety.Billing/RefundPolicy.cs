namespace Gabinety.Billing;

public enum MoneyEvent
{
    ClientCancelledEarly,
    ClientCancelledLate,
    PractitionerCancelled,
    HoldExpiredPaymentSucceeded,
    CompletedNoDispute,
    ClientNoShow,
    DisputeRelease,
    DisputeRefundFull,
    DisputeRefundPartial,
}

/// <summary>CONTRACTS 9.2 as pure functions. No clock: the caller passes <c>now</c>.</summary>
public static class RefundPolicy
{
    public static readonly TimeSpan FullRefundWindow = TimeSpan.FromHours(24);

    public static MoneyEvent ForClientCancellation(DateTimeOffset start, DateTimeOffset now)
        => start - now >= FullRefundWindow ? MoneyEvent.ClientCancelledEarly : MoneyEvent.ClientCancelledLate;

    /// <summary>
    /// What goes back to the client for an event (CONTRACTS 9.2; E-03: the platform is the seller, so there is no provider share and no fee to compute).
    /// <paramref name="refund"/> is required for, and only for, <see cref="MoneyEvent.DisputeRefundPartial"/>.
    /// </summary>
    public static Money RefundFor(MoneyEvent e, Money price, Money? refund = null)
    {
        if (refund.HasValue != (e == MoneyEvent.DisputeRefundPartial))
            throw new ArgumentException("A refund amount is required for, and only for, DisputeRefundPartial.", nameof(refund));
        var zero = price with { Minor = 0 };

        switch (e)
        {
            case MoneyEvent.ClientCancelledEarly:
            case MoneyEvent.PractitionerCancelled:
            case MoneyEvent.HoldExpiredPaymentSucceeded:
            case MoneyEvent.DisputeRefundFull:
                return price;
            case MoneyEvent.ClientCancelledLate:
            case MoneyEvent.CompletedNoDispute:
            case MoneyEvent.ClientNoShow:
            case MoneyEvent.DisputeRelease:
                return zero;
            case MoneyEvent.DisputeRefundPartial:
                if (refund!.Value.Minor < 0 || refund.Value.Minor > price.Minor) throw new ArgumentOutOfRangeException(nameof(refund));
                return refund.Value;
            default:
                throw new ArgumentOutOfRangeException(nameof(e));
        }
    }
}
