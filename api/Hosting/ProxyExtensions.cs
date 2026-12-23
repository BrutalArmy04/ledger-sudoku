using Microsoft.AspNetCore.HttpOverrides;

namespace LedgerSudoku.Api.Hosting;

public static class ProxyExtensions
{
    public static WebApplication UseLedgerHttps(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.Environment.IsDevelopment())
        {
            return app;
        }

        // TLS ends at the Container Apps ingress, so the original scheme arrives only in this header.
        // Any proxy is trusted because the ingress has no fixed address to pin. This is safe only
        // while the API is reachable through that ingress and nothing else.
        var forwardedHeaders = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        forwardedHeaders.KnownIPNetworks.Clear();
        forwardedHeaders.KnownProxies.Clear();

        app.UseForwardedHeaders(forwardedHeaders);
        app.UseHsts();
        app.UseHttpsRedirection();

        return app;
    }
}
