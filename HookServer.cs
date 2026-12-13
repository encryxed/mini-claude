using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace MiniClaude;

/// <summary>Loopback-only HTTP endpoint that Claude Code's "http" hooks POST to.</summary>
public sealed class HookServer
{
    public const int Port = 47823;
    public const string HookPath = "/miniclaude/hook";
    public static string Url => $"http://127.0.0.1:{Port}{HookPath}";

    private WebApplication? _app;
    private readonly ConcurrentDictionary<string, (IntPtr Hwnd, DateTime At)> _windows = new();

    public async Task<bool> StartAsync(Func<JsonObject, IntPtr, CancellationToken, Task<string?>> handler)
    {
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                ContentRootPath = AppContext.BaseDirectory,
                Args = Array.Empty<string>(),
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(o =>
            {
                o.Listen(IPAddress.Loopback, Port);
                o.AddServerHeader = false;
                o.Limits.MaxRequestBodySize = 16 * 1024 * 1024;
            });
            var app = builder.Build();

            app.MapGet("/miniclaude/ping", () => Results.Text("mini-claude ok"));

            app.MapPost(HookPath, async (HttpContext ctx) =>
            {
                // Browsers always send Origin on cross-site POSTs; Claude Code never does. Also pin the Host
                // header so a DNS-rebinding page can't talk to us.
                if (ctx.Request.Headers.ContainsKey("Origin")) return Results.StatusCode(403);
                var host = ctx.Request.Host.Host;
                if (host != "127.0.0.1" && host != "localhost") return Results.StatusCode(403);

                string text;
                using (var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8))
                    text = await reader.ReadToEndAsync(ctx.RequestAborted);

                JsonObject? ev = null;
                try { ev = JsonNode.Parse(text) as JsonObject; } catch { /* not JSON: ignore */ }
                if (ev == null) return Results.Ok();

                IntPtr hwnd = ResolveWindow(ev, ctx.Connection.RemotePort);
                string? body = null;
                try { body = await handler(ev, hwnd, ctx.RequestAborted); }
                catch (Exception ex) { Log.Write("hook handler failed: " + ex); }

                // Empty 200 = "no opinion", Claude carries on normally.
                return string.IsNullOrEmpty(body) ? Results.Ok() : Results.Text(body, "application/json", Encoding.UTF8);
            });

            await app.StartAsync();
            _app = app;
            Log.Write($"hook server listening on {Url}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("hook server failed to start: " + ex.Message);
            return false;
        }
    }

    private IntPtr ResolveWindow(JsonObject ev, int remotePort)
    {
        string sid = J.Str(ev["session_id"]) ?? "";
        if (sid.Length == 0) return IntPtr.Zero;
        if (_windows.TryGetValue(sid, out var c))
        {
            if (c.Hwnd != IntPtr.Zero && Native.IsWindow(c.Hwnd)) return c.Hwnd;
            if (c.Hwnd == IntPtr.Zero && DateTime.Now - c.At < TimeSpan.FromSeconds(60)) return IntPtr.Zero;
        }
        var h = Native.FindOwnerWindow(remotePort, Port);
        _windows[sid] = (h, DateTime.Now);
        return h;
    }

    public async Task StopAsync()
    {
        if (_app == null) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _app.StopAsync(cts.Token);
            await _app.DisposeAsync();
        }
        catch (Exception ex) { Log.Write("hook server stop: " + ex.Message); }
        _app = null;
    }
}
