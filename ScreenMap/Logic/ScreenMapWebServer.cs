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
    private Task _listenerTask;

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
        _listenerTask = Task.Run(() => ListenAsync(_cts.Token));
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
        var path = context.Request.Url?.AbsolutePath ?? "";
        if (path.EndsWith("/image.png", StringComparison.OrdinalIgnoreCase))
            ServeImage(context);
        else
            ServeHtml(context);
    }

    private void ServeImage(HttpListenerContext context)
    {
        try
        {
            var png = _renderSnapshot(SnapshotSize);
            if (png == null)
            {
                context.Response.StatusCode = 503;
                context.Response.Close();
                return;
            }
            context.Response.ContentType = "image/png";
            context.Response.Headers["Cache-Control"] = "no-cache, no-store";
            context.Response.ContentLength64 = png.Length;
            context.Response.OutputStream.Write(png, 0, png.Length);
        }
        catch { context.Response.StatusCode = 500; }
        finally { context.Response.Close(); }
    }

    private void ServeHtml(HttpListenerContext context)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(HtmlPage);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes);
        }
        finally { context.Response.Close(); }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _listener.Close(); } catch { }
    }
}
