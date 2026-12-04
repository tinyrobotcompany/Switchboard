using System.Security.Cryptography;
using System.Text;

namespace Switchboard.Api.Tests.Ui;

/// <summary>
/// A small exported UI on disk, shaped like a Next.js static export: inline scripts, an external script, a
/// nested page, a dot file, and a secret next to (outside) the UI folder that must never be served.
/// </summary>
internal sealed class UiFixture : IDisposable
{
    public const string IndexScript = "self.__next_f=self.__next_f||[]";
    public const string IdScript = "(self.__next_s=self.__next_s||[]).push([0,{}])";
    public const string NestedScript = "self.__nested=1";
    public const string SecretText = "outside the UI folder";

    private readonly string parent = Path.Combine(Path.GetTempPath(), "switchboard-ui-tests", Guid.NewGuid().ToString("N"));

    public UiFixture()
    {
        Root = Path.Combine(parent, "out");
        Write("index.html", $"<!DOCTYPE html><html><head><script src=\"/_next/static/app.js\" async=\"\"></script></head>" +
            $"<body><h1>Switchboard</h1><script>{IndexScript}</script><script id=\"_R_\">{IdScript}</script></body></html>");
        Write("sessions/index.html", $"<html><body><script>{NestedScript}</script><script>{IndexScript}</script></body></html>");
        Write("_next/static/app.js", "console.log('app');");
        Write(".env", "NOT_PUBLIC=1");
        Write(".hidden.js", "hidden();");
        Write("api/health", "static file shadowing the API");
        Write("api/sessions/index.html", "static file shadowing the API");
        File.WriteAllText(Path.Combine(parent, "secret.txt"), SecretText);
    }

    public string Root { get; }

    public static string HashOf(string script) =>
        $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'";

    public void Dispose() => Directory.Delete(parent, recursive: true);

    private void Write(string relativePath, string text)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
