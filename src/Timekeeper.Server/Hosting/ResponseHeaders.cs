using Microsoft.Net.Http.Headers;

namespace Timekeeper.Server.Hosting;

/// <summary>
/// Installed apps keep index.html with its headers. After a change here, raise headersRevision in service-worker.published.js.
/// </summary>
public static class ResponseHeaders
{
    // The app uses none of these. The clipboard and the share sheet are needed and therefore not listed.
    private const string PermissionsPolicy =
        "accelerometer=(), camera=(), display-capture=(), geolocation=(), gyroscope=(), hid=(), magnetometer=(), "
        + "microphone=(), midi=(), payment=(), serial=(), usb=()";

    // These files must be revalidated, otherwise an installed PWA does not notice an update.
    private static readonly string[] UncachedFiles =
        ["/service-worker.js", "/service-worker-assets.js", "/manifest.webmanifest"];

    public static IServiceCollection AddResponseHeaders(this IServiceCollection services) =>
        services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(365);

            // Other hosts of the domain are none of our business, and preloading can hardly be taken back.
            options.IncludeSubDomains = false;
            options.Preload = false;
        });

    public static IApplicationBuilder UseResponseHeaders(this IApplicationBuilder app)
    {
        var contentSecurityPolicy = ContentSecurityPolicy(
            app.ApplicationServices.GetRequiredService<IHostEnvironment>().IsDevelopment());

        // Sends its header only with HTTPS and never for localhost, where other projects use HTTP.
        app.UseHsts();

        return app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = PermissionsPolicy;

                // Not only for HTML: a service worker is subject to the policy which came with its script.
                headers.ContentSecurityPolicy = contentSecurityPolicy;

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

    private static string ContentSecurityPolicy(bool isDevelopment)
    {
        // The user can enter any server for the sync, so its address is not known here. HTTP is allowed only on the same
        // device. The policy syntax has no IPv6 addresses, so "http://[::1]" cannot be listed. SyncServer in Core checks the same
        // rule before a sync, so that the user sees the reason.
        var connect = "'self' https: http://localhost:* http://127.0.0.1:*";
        if (isDevelopment)
        {
            // Hot reload of "dotnet watch" and Visual Studio.
            connect += " ws://localhost:* wss://localhost:*";
        }

        return string.Join("; ",
            "default-src 'none'",

            // Compiling WebAssembly needs its own permission. It does not allow eval() for JavaScript.
            "script-src 'self' 'wasm-unsafe-eval'",
            "style-src 'self'",
            "img-src 'self'",
            $"connect-src {connect}",
            "manifest-src 'self'",
            "worker-src 'self'",
            "object-src 'none'",
            "base-uri 'self'",

            // All forms are handled by the app. The sign-in is a redirect, and its form belongs to the page of Microsoft.
            "form-action 'none'",
            "frame-ancestors 'none'");
    }
}
