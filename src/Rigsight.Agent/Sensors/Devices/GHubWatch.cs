using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Rigsight.Core;

namespace Rigsight.Agent.Sensors.Devices;

/// <summary>
/// Says when Logitech G HUB's battery figures change, so the taskbar follows G HUB within seconds and not at the next
/// minute's reading (the user, 2026-11-30: the taskbar said 45% while G HUB said 30%). One connection to G HUB is kept open
/// on a thread of its own, asking it to tell of changes; until it has told of one, each device's battery is also asked for
/// every <see cref="AskEvery"/> over the same connection. It only says that something changed: the readings themselves are
/// taken by <see cref="DeviceBatteries"/>, as each minute. Without G HUB it looks for it now and then and does nothing else.
/// </summary>
internal sealed class GHubWatch : IDisposable
{
    private static readonly Uri GHub = new("ws://127.0.0.1:9010");

    private readonly Uri _address;
    private readonly Action _changed;
    private readonly Func<bool> _running;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private string _lastSaid = "";

    /// <summary>How often a device's battery is asked for while G HUB hasn't told of a change itself.</summary>
    internal TimeSpan AskEvery { get; }

    /// <summary>How long until it's tried again when G HUB isn't there or the connection ended.</summary>
    internal TimeSpan TryEvery { get; }

    /// <param name="changed">Called when a battery, or a device being on, changed (any thread).</param>
    public GHubWatch(Action changed, Uri? address = null, Func<bool>? running = null, TimeSpan? askEvery = null, TimeSpan? tryEvery = null)
    {
        AskEvery = askEvery ?? TimeSpan.FromSeconds(10);
        TryEvery = tryEvery ?? TimeSpan.FromSeconds(30);
        _changed = changed;
        _address = address ?? GHub;
        _running = running ?? (() =>
        {
            var found = Process.GetProcessesByName("lghub_agent");
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        });
        _thread = new Thread(Loop) { IsBackground = true, Name = "G HUB changes", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                if (_running()) Listen();
                else Say("G HUB isn't running: its changes aren't followed");
            }
            catch (Exception ex) when (!_stop.IsCancellationRequested)
            {
                Say($"Following G HUB's changes ended, read once a minute until it answers again: {ex.GetBaseException().GetType().Name} {ex.GetBaseException().Message}");
            }
            catch { return; }
            _stop.Token.WaitHandle.WaitOne(TryEvery);
        }
    }

    private void Listen()
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "file://");
        ws.Options.AddSubProtocol("json");
        using (var opening = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            opening.CancelAfter(10_000);
            ws.ConnectAsync(_address, opening.Token).GetAwaiter().GetResult();
        }
        Send(ws, "SUBSCRIBE", "/battery/state/changed");
        Send(ws, "SUBSCRIBE", "/devices/state/changed");
        Send(ws, "GET", "/devices/list");
        Say("Following G HUB's battery changes");

        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        Task<WebSocketReceiveResult>? receiving = null;
        // Each device asked for: what it last said, to know a change by.
        var last = new Dictionary<string, string?>();
        bool told = false;
        long asked = Environment.TickCount64;
        while (!_stop.IsCancellationRequested)
        {
            receiving ??= ws.ReceiveAsync(buffer, _stop.Token);
            // One wait for both: a message, or the time to ask.
            if (!receiving.Wait((int)Math.Max(1, told ? 60_000 : AskEvery.TotalMilliseconds - (Environment.TickCount64 - asked)), _stop.Token))
            {
                if (told) continue;
                asked = Environment.TickCount64;
                foreach (string id in last.Keys.ToList()) Send(ws, "GET", $"/battery/{id}/state");
                // The devices again too: one that was off when this began.
                Send(ws, "GET", "/devices/list");
                continue;
            }
            var r = receiving.Result;
            receiving = null;
            if (r.MessageType == WebSocketMessageType.Close) throw new IOException("G HUB closed the connection");
            message.Write(buffer, 0, r.Count);
            if (message.Length > 16 * 1024 * 1024) throw new IOException("a message over 16 MB");
            if (!r.EndOfMessage) continue;
            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                root = doc.RootElement.Clone();
            }
            catch (JsonException) { continue; } // not one of ours
            finally { message.SetLength(0); }

            string path = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
            if (path.EndsWith("/state/changed", StringComparison.Ordinal))
            {
                // The answer to having asked to be told carries no payload: only the telling itself does.
                if (!root.TryGetProperty("payload", out _) || (root.TryGetProperty("verb", out var verb) && verb.GetString() == "SUBSCRIBE")) continue;
                if (!told && path.StartsWith("/battery/", StringComparison.Ordinal))
                {
                    told = true;
                    Log.Write("devices", "G HUB tells of battery changes itself: not asked for between minutes any more");
                }
                _changed();
            }
            else if (path == "/devices/list")
            {
                foreach (var d in GHubBatteries.Devices(root) ?? [])
                    if (last.TryAdd(d.Id, null)) Send(ws, "GET", $"/battery/{d.Id}/state");
            }
            else if (IdOf(path) is { } id && last.TryGetValue(id, out string? before))
            {
                // Off: no battery answer, said the same way as a figure so turning on or off is a change too.
                string now = GHubBatteries.Battery(root) is { } b ? $"{b.Percent}|{b.Charging}|{b.Full}" : "none";
                last[id] = now;
                if (before is not null && before != now) _changed();
            }
        }
    }

    private static string? IdOf(string path) =>
        path.StartsWith("/battery/", StringComparison.Ordinal) && path.EndsWith("/state", StringComparison.Ordinal) && path.Length > "/battery//state".Length
            ? path["/battery/".Length..^"/state".Length] : null;

    private void Send(ClientWebSocket ws, string verb, string path) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { msgId = "", verb, path })), WebSocketMessageType.Text, true, _stop.Token).GetAwaiter().GetResult();

    private void Say(string what)
    {
        if (what == _lastSaid) return;
        _lastSaid = what;
        Log.Write("devices", what);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _thread.Join(3000);
    }
}
