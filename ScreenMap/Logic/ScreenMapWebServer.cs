using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenMap.Logic;

public class ScreenMapWebServer : IDisposable
{
    public const int Port = 5001;
    private const int AccessDenied = 5;

    private readonly HttpListener _listener;
    private readonly Func<Size, byte[]> _renderSnapshot;
    private CancellationTokenSource _cts;

    private static readonly Size SnapshotSize = new Size(1280, 720);

    private const string HtmlPage = """
        <!DOCTYPE html>
        <html>
        <head>
          <title>ScreenMap – Players View</title>
          <style>
            * { margin: 0; padding: 0; box-sizing: border-box }
            body { background: #000; display: flex; justify-content: center;
                   align-items: center; min-height: 100vh }
            img { max-width: 100vw; max-height: 100vh; object-fit: contain }
          </style>
        </head>
        <body>
          <img id="map" src="/image.png" />
          <script>
            const img = document.getElementById('map');
            setInterval(() => { img.src = '/image.png?t=' + Date.now(); }, 1000);
          </script>
        </body>
        </html>
        """;

    public ScreenMapWebServer(Func<Size, byte[]> renderSnapshot)
    {
        _renderSnapshot = renderSnapshot;
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{Port}/");
    }

    public bool IsRunning => _cts != null;

    /// <summary>Starts serving. Returns false with a message for the user when the port can't be used.</summary>
    public bool TryStart(out string error)
    {
        try
        {
            _listener.Start();
        }
        catch (HttpListenerException ex)
        {
            error = ex.ErrorCode == AccessDenied
                ? "Web server could not start (Access Denied).\n" +
                  "Run this once as Administrator to register the URL ACL:\n" +
                  $"  netsh http add urlacl url=http://+:{Port}/ user=Everyone\n" +
                  "After that, the app can run as a normal user."
                : $"Web server could not start on port {Port}.\n{ex.Message}\n\n" +
                  "Another program, or a second copy of ScreenMap, may be using the port. " +
                  "Everything except the web view and sharing still works.";
            return false;
        }
        error = null;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ListenAsync(_cts.Token));
        return true;
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(ct);
                _ = Task.Run(() => HandleRequest(context), ct);
            }
            catch (OperationCanceledException) { break; }
            catch { /* listener closed or transient error */ }
        }
    }

    private void HandleRequest(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var path = context.Request.Url?.AbsolutePath ?? "";
            bool image = path.EndsWith("/image.png", StringComparison.OrdinalIgnoreCase);
            var body = image ? _renderSnapshot(SnapshotSize) : Encoding.UTF8.GetBytes(HtmlPage);
            if (body == null)
            {
                response.StatusCode = 503;
                return;
            }
            response.ContentType = image ? "image/png" : "text/html; charset=utf-8";
            if (image) response.Headers["Cache-Control"] = "no-cache, no-store";
            response.ContentLength64 = body.Length;
            response.OutputStream.Write(body);
        }
        catch { response.StatusCode = 500; }
        finally { response.Close(); }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _listener.Close(); } catch { }
    }
}
