using Microsoft.Net.Http.Headers;

namespace Timekeeper.Server.Hosting;

public static class ResponseHeaders
{
    // These files must be revalidated, otherwise an installed PWA does not notice an update.
    private static readonly string[] UncachedFiles =
        ["/service-worker.js", "/service-worker-assets.js", "/manifest.webmanifest"];

    public static IApplicationBuilder UseResponseHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";

                // HTML is always index.html, also when it answers a deep link.
                if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
                    || UncachedFiles.Contains(context.Request.Path.Value, StringComparer.OrdinalIgnoreCase))
                {
                    headers[HeaderNames.CacheControl] = "no-cache";
                }

                return Task.CompletedTask;
            });
            return next(context);
        });
}
