using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace Switchboard.Api.Ui;

/// <summary>
/// Serves the exported UI (SWB-042, #36) and puts the policy and security headers on every response. Files come
/// only from the UI folder: the file provider refuses paths that leave it and does not serve dot files.
/// </summary>
public static class StaticUi
{
    /// <summary>Adds the headers to every response. Goes first, so refusals from later middleware carry them too.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, string? uiRoot)
    {
        var policy = ContentSecurityPolicy.For(uiRoot is null ? [] : InlineScriptHashes.Compute(uiRoot));
        return app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = policy;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });
    }

    /// <summary>Serves the UI folder, with <c>index.html</c> for a folder path. Without a folder, nothing is served.</summary>
    public static IApplicationBuilder UseUiFiles(this IApplicationBuilder app, string? uiRoot)
    {
        if (uiRoot is null)
        {
            return app;
        }

        if (!Directory.Exists(uiRoot))
        {
            throw new InvalidOperationException(
                "Switchboard:UiRoot does not exist. Build the UI (next build in frontend/) or point it at frontend/out.");
        }

        var files = new PhysicalFileProvider(Path.GetFullPath(uiRoot));
        // /api belongs to the API: a file under api/ in the export never answers for it.
        return app.UseWhen(
            context => !context.Request.Path.StartsWithSegments("/api"),
            ui => ui.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files })
                .UseStaticFiles(new StaticFileOptions { FileProvider = files, OnPrepareResponse = AskBeforeReuse }));
    }

    /// <summary>
    /// A page, and every other file without a content hash in its name, must be checked with the server before the browser
    /// reuses it: Chrome otherwise kept showing the page from before an update, which loads the old code (Simon,
    /// 2026-12-09). Next.js names the files under <c>/_next/static/</c> by their content, so a new release has new names
    /// and those may be cached.
    /// </summary>
    private static void AskBeforeReuse(StaticFileResponseContext context)
    {
        if (!context.Context.Request.Path.StartsWithSegments("/_next/static"))
        {
            context.Context.Response.Headers.CacheControl = "no-cache";
        }
    }
}
