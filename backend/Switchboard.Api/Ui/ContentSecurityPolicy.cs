namespace Switchboard.Api.Ui;

/// <summary>
/// The Content Security Policy of ADR-0004 §6. A Next.js static export has inline scripts and no server render
/// for a nonce, so each inline script is allowed by its hash (ADR-0006); <c>'unsafe-inline'</c> never is for scripts.
/// Styles may be inline: the terminal view (xterm.js) adds its own style elements (ADR-0004 §6, decision of 2026-12-06).
/// </summary>
public static class ContentSecurityPolicy
{
    /// <param name="scriptHashes">Source expressions such as <c>'sha256-…'</c>, from <see cref="InlineScriptHashes"/>.</param>
    public static string For(IReadOnlyList<string> scriptHashes)
    {
        var scripts = string.Join(' ', ["'self'", .. scriptHashes]);
        return $"default-src 'self'; connect-src 'self'; script-src {scripts}; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'";
    }
}
