using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Switchboard.Api.Security;

/// <summary>
/// The two secrets made new at each start (ADR-0004 §2 and §3): the token, written to the state directory for
/// the browser link and the hook command, and the session secret, which only ever travels in the cookie.
/// Deliberately not a record, so no generated <c>ToString</c> can print either value.
/// </summary>
public sealed class StartupSecrets
{
    private const int SecretBytes = 32;

    private StartupSecrets(string token, string sessionSecret)
    {
        Token = token;
        SessionSecret = sessionSecret;
    }

    public string Token { get; }

    public string SessionSecret { get; }

    public static StartupSecrets Create() => new(NewSecret(), NewSecret());

    public bool IsToken(string? candidate) => MatchesInConstantTime(Token, candidate);

    public bool IsSessionSecret(string? candidate) => MatchesInConstantTime(SessionSecret, candidate);

    private static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));

    private static bool MatchesInConstantTime(string secret, string? candidate) =>
        candidate is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(candidate));
}
