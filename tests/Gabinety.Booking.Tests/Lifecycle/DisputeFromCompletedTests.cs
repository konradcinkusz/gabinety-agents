using System.Net;
using Gabinety.Contracts.Booking;
using Microsoft.EntityFrameworkCore;
using AccessStatus = Gabinety.Billing.AccessStatus;

namespace Gabinety.Booking.Tests;

/// <summary>A-03: the dispute right lasts until end + 72 h, also after the package completed.</summary>
public class DisputeFromCompletedTests : IDisposable
{
    readonly CreateHost h = Life.Host(new RecordingProvider());
    public void Dispose() => h.Dispose();

    static readonly object Body = new { kind = "not_as_described", text = "demo-dispute-text: it was not what the offer said" };

    /// <summary>A one-hour package that auto-completed 48 h after its end (start + 49 h); the clock is left there.</summary>
    async Task<Guid> Completed()
    {
        var id = await Auto.Seed(h, TimeSpan.FromHours(48));
        Assert.Equal(1, await Auto.Job(h).CompleteDueAsync(h.Clock.GetUtcNow(), default));
        Assert.Equal(AccessStatus.Completed, (await Life.Row(h, id)).Status);
        return id;
    }

    [Fact]
    public async Task A_dispute_at_start_plus_60_h_on_a_Completed_access_succeeds()
    {
        var id = await Completed();
        h.Clock.Advance(TimeSpan.FromHours(11)); // start + 60 h
        var r = await DisputeApiTests.Dispute(h, id, Life.Client, Body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(AccessStatus.Disputed, (await Life.Row(h, id)).Status);
    }

    [Theory]
    [InlineData(72, 59, true)]   // hours since the start; the package ends at start + 1 h, so the right ends at start + 73 h
    [InlineData(73, 0, false)]
    [InlineData(74, 0, false)]
    public async Task The_right_ends_at_end_plus_72_h_and_not_a_moment_later(int hours, int minutes, bool ok)
    {
        var id = await Completed();
        h.Clock.Advance(TimeSpan.FromHours(hours - 49) + TimeSpan.FromMinutes(minutes));
        var r = await DisputeApiTests.Dispute(h, id, Life.Client, Body);
        Assert.Equal(ok ? HttpStatusCode.OK : HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ok ? AccessStatus.Disputed : AccessStatus.Completed, (await Life.Row(h, id)).Status);
    }

    [Fact]
    public async Task A_release_closes_the_claim_without_a_refund()
    {
        var id = await Completed();
        h.Clock.Advance(TimeSpan.FromHours(11));
        Assert.Equal(HttpStatusCode.OK, (await DisputeApiTests.Dispute(h, id, Life.Client, Body)).StatusCode);

        var resolve = await Adm.Resolve(h, id, Adm.Body("release"));
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        var b = await Life.Row(h, id);
        Assert.Equal((AccessStatus.Resolved, "release"), (b.Status, b.DisputeResolution));
        Assert.Empty(await Life.RefundRows(h, id));
    }

    [Fact]
    public async Task A_full_refund_after_such_a_dispute_resolves_the_access()
    {
        var id = await Completed();
        h.Clock.Advance(TimeSpan.FromHours(11));
        await DisputeApiTests.Dispute(h, id, Life.Client, Body);
        Assert.Equal(HttpStatusCode.OK, (await Adm.Resolve(h, id, Adm.Body("refund_full"))).StatusCode);
        Assert.Equal((AccessStatus.Resolved, "refund_full"), ((await Life.Row(h, id)) is var b ? (b.Status, b.DisputeResolution) : default));
    }

    [Fact]
    public async Task Only_the_client_may_dispute_a_Completed_access()
    {
        var id = await Completed();
        Assert.Equal(HttpStatusCode.NotFound, (await DisputeApiTests.Dispute(h, id, "demo-stranger", Body)).StatusCode);
        Assert.Equal(AccessStatus.Completed, (await Life.Row(h, id)).Status);
    }
}
