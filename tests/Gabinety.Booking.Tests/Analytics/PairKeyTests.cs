using System.Security.Cryptography;
using System.Text;
using Gabinety.Billing;
using Gabinety.Booking.Features.Lifecycle.Core;
using Gabinety.Booking.Features.Analytics;
using AccessStatus = Gabinety.Billing.AccessStatus;
using AccessTrigger = Gabinety.Billing.AccessTrigger;

namespace Gabinety.Booking.Tests;

public class PairKeyTests
{
    static readonly Guid P = Guid.Parse("11111111-2222-3333-4444-555555555555");
    static string Long(char c = 'c') => "demo-" + new string(c, 59); // 64 characters

    [Fact]
    public void Ids_that_fit_give_exactly_the_spec_format()
    {
        var client = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee").ToString();
        Assert.Equal($"{client}:{P}", PairKey.For(client, P));
        Assert.Equal(73, PairKey.For(client, P).Length);
        var edge = new string('x', 80 - 37); // 43 + ':' + 36 = 80
        Assert.Equal($"{edge}:{P}", PairKey.For(edge, P));
        Assert.Equal(80, PairKey.For(edge, P).Length);
    }

    [Fact]
    public void A_64_character_client_id_gives_the_hashed_form_that_is_stable_and_fits()
    {
        var client = Long();
        Assert.Equal(64, client.Length);
        var key = PairKey.For(client, P);
        var expected = "h:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{client}:{P}"))).ToLowerInvariant();
        Assert.Equal(expected, key);
        Assert.Equal(66, key.Length);
        Assert.Equal(key, PairKey.For(client, P));
        Assert.Equal(key.ToLowerInvariant(), key);
        Assert.Equal(81, $"{new string('x', 44)}:{P}".Length); // one over the edge is hashed
        Assert.StartsWith("h:", PairKey.For(new string('x', 44), P));
    }

    [Fact]
    public void Different_long_pairs_get_different_keys()
    {
        Assert.NotEqual(PairKey.For(Long('a'), P), PairKey.For(Long('b'), P));
        Assert.NotEqual(PairKey.For(Long('a'), P), PairKey.For(Long('a'), Guid.NewGuid()));
    }
}
