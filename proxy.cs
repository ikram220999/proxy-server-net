using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// Minimal reverse proxy:
// Incoming:  http://test.app:8081/<path>?<query>
// Forward to: http://localhost:8080/<path>?<query>
//
// Notes:
// - For port 80 you'll likely need admin + URLACL. Start with 8081.
// - This is HTTP-only (no WebSockets yet).
internal static class Proxy
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static async Task Main()
    {
        const string listenHost = "test.app";
        const int listenPort = 8081;
        const string upstreamBase = "http://localhost:8080";

        // HttpListener prefix must end with '/'.
        // Use localhost so it works without URLACL/admin on most machines.
        // If you want to bind to test.app or all hosts, you’ll need a URLACL reservation.
        string prefix = $"http://localhost:{listenPort}/";

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        Console.WriteLine($"Reverse proxy listening on {prefix}");
        Console.WriteLine($"Suggested URL: http://{listenHost}:{listenPort}/");
        Console.WriteLine($"Forwarding to: {upstreamBase}");
        Console.WriteLine("Press Ctrl+C to stop.");

        while (true)
        {
            var ctx = await listener.GetContextAsync();
            _ = Task.Run(() => Handle(ctx, upstreamBase));
        }
    }

    private static async Task Handle(HttpListenerContext ctx, string upstreamBase)
    {
        var req = ctx.Request;
        var res = ctx.Response;

        try
        {
            var upstreamUri = new Uri(upstreamBase + req.RawUrl);
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {req.HttpMethod} {req.Url}  ->  {upstreamUri}");

            using var upstreamReq = new HttpRequestMessage(new HttpMethod(req.HttpMethod), upstreamUri);

            // Copy request body (if any)
            if (req.HasEntityBody)
            {
                // Buffering is simplest; good enough for a first pass.
                using var ms = new MemoryStream();
                await req.InputStream.CopyToAsync(ms);
                ms.Position = 0;
                upstreamReq.Content = new ByteArrayContent(ms.ToArray());

                if (!string.IsNullOrWhiteSpace(req.ContentType))
                    upstreamReq.Content.Headers.TryAddWithoutValidation("Content-Type", req.ContentType);
            }

            // Copy headers (skip hop-by-hop + ones HttpClient controls)
            foreach (string headerName in req.Headers.AllKeys.Where(k => !string.IsNullOrWhiteSpace(k))!)
            {
                if (IsHopByHopHeader(headerName)) continue;
                if (string.Equals(headerName, "Host", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(headerName, "Content-Length", StringComparison.OrdinalIgnoreCase)) continue;

                var values = req.Headers.GetValues(headerName);
                if (values is null) continue;

                // Content headers go on Content when present
                if (upstreamReq.Content != null && IsContentHeader(headerName))
                {
                    upstreamReq.Content.Headers.TryAddWithoutValidation(headerName, values);
                }
                else
                {
                    upstreamReq.Headers.TryAddWithoutValidation(headerName, values);
                }
            }

            using var upstreamRes = await Http.SendAsync(
                upstreamReq,
                HttpCompletionOption.ResponseHeadersRead,
                CancellationToken.None
            );

            res.StatusCode = (int)upstreamRes.StatusCode;
            res.StatusDescription = upstreamRes.ReasonPhrase ?? "";

            // Copy response headers (skip hop-by-hop)
            foreach (var header in upstreamRes.Headers)
            {
                if (IsHopByHopHeader(header.Key)) continue;
                TrySetResponseHeader(res, header.Key, header.Value);
            }
            foreach (var header in upstreamRes.Content.Headers)
            {
                if (IsHopByHopHeader(header.Key)) continue;
                TrySetResponseHeader(res, header.Key, header.Value);
            }

            // Best-effort: make sure content-type is set for browser rendering
            if (upstreamRes.Content.Headers.ContentType is not null)
            {
                res.ContentType = upstreamRes.Content.Headers.ContentType.ToString();
            }

            await using var upstreamStream = await upstreamRes.Content.ReadAsStreamAsync();
            await upstreamStream.CopyToAsync(res.OutputStream);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Proxy error: {ex.Message}");
            res.StatusCode = 502;
            res.ContentType = "text/plain; charset=utf-8";
            using var writer = new StreamWriter(res.OutputStream);
            await writer.WriteAsync("Bad Gateway\n\n" + ex);
        }
        finally
        {
            try { res.OutputStream.Close(); } catch { /* ignore */ }
        }
    }

    private static bool IsHopByHopHeader(string name)
    {
        // RFC 7230 hop-by-hop headers
        return name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
            || name.Equals("TE", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Trailer", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsContentHeader(string name)
    {
        return name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase);
    }

    private static void TrySetResponseHeader(HttpListenerResponse res, string name, System.Collections.Generic.IEnumerable<string> values)
    {
        try
        {
            // Some headers are restricted in HttpListener and must be set via properties.
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                res.ContentType = string.Join(", ", values);
                return;
            }
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                // HttpListener manages this; ignore.
                return;
            }

            res.Headers[name] = string.Join(", ", values);
        }
        catch
        {
            // Ignore restricted/invalid header sets.
        }
    }
}

