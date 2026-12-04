using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Switchboard.Api.Ui;

/// <summary>
/// Hashes the inline scripts of every exported page, once at start-up, for the policy's <c>script-src</c>.
/// The export does not change while the server runs; after a rebuild, the server is started again.
/// </summary>
public static partial class InlineScriptHashes
{
    /// <returns>Distinct <c>'sha256-…'</c> source expressions in ordinal order; none when the folder is missing.</returns>
    public static IReadOnlyList<string> Compute(string uiRoot)
    {
        if (!Directory.Exists(uiRoot))
        {
            return [];
        }

        return Directory.EnumerateFiles(uiRoot, "*.html", SearchOption.AllDirectories)
            .SelectMany(page => InlineScript().Matches(File.ReadAllText(page, Encoding.UTF8)))
            .Select(script => SourceExpression(script.Groups["body"].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // The browser hashes the exact UTF-8 text between the tags.
    private static string SourceExpression(string script) =>
        $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'";

    // A script element without a src attribute; its body cannot contain "</script>".
    [GeneratedRegex(@"<script(?![^>]*\ssrc\s*=)[^>]*>(?<body>.*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex InlineScript();
}
