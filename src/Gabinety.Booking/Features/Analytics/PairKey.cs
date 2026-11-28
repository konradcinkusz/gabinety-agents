using System.Security.Cryptography;
using System.Text;

namespace Gabinety.Booking.Features.Analytics;

/// <summary>
/// The <c>pairKey</c> of a pair in the pair counts (T-10.03; review moderation, not money: E-03 removed the platform fee it once also served). The spec format is <c>&lt;client_user_id&gt;:&lt;practitioner_id&gt;</c> in a
/// column of 80 characters. When that string fits it is used as is; when it does not (a long client user id) the key is
/// <c>h:</c> + the lowercase hex SHA-256 of the UTF-8 bytes of that string (66 characters). The mapping is deterministic and collision-resistant,
/// so a long client id always gives a key of a fixed size.
/// </summary>
public static class PairKey
{
    public const int MaxLength = 80;

    public static string For(string clientUserId, Guid agentId)
    {
        var spec = $"{clientUserId}:{agentId}";
        return spec.Length <= MaxLength ? spec : "h:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(spec)));
    }
}
