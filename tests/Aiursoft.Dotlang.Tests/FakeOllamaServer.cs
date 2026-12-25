using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Aiursoft.Dotlang.Tests;

internal sealed class FakeOllamaServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;
    private readonly Func<string, string> _responder;

    public string Url { get; }
    public int RequestCount { get; private set; }

    public FakeOllamaServer(Func<string, string>? responder = null)
    {
        _responder = responder ?? (_ => "```\nTranslated Text\n```");

        var port = GetAvailablePort();
        Url = $"http://127.0.0.1:{port}/v1/chat/completions";
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _loopTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private static int GetAvailablePort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            try
            {
                RequestCount++;
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync(ct);

                var replyContent = _responder(body);
                var payload = JsonSerializer.Serialize(new
                {
                    choices = new[]
                    {
                        new
                        {
                            message = new
                            {
                                role = "assistant",
                                content = replyContent
                            }
                        }
                    }
                });

                var bytes = Encoding.UTF8.GetBytes(payload);
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes, ct);
                context.Response.OutputStream.Close();
            }
            catch
            {
                try
                {
                    context.Response.Abort();
                }
                catch
                {
                    // Ignore abort errors during shutdown.
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        try
        {
            _listener.Stop();
            _listener.Close();
        }
        catch
        {
            // Ignore close errors.
        }

        try
        {
            await _loopTask;
        }
        catch
        {
            // Ignore cancellation on shutdown.
        }

        _cts.Dispose();
    }
}
