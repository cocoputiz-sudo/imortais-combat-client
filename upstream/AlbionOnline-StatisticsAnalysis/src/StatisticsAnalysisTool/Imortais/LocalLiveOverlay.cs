using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.Trade;

namespace StatisticsAnalysisTool.Imortais;

// An opt-in local source for OBS. This class makes no outbound connection and exports no ledger.
// Optional session kill fame is fetched by ImortaisEventBridge from the paired War Room and handed in.
public static class LocalLiveOverlay
{
    private const int Port = 17843;
    private static readonly object Gate = new();
    private static TcpListener? _listener;
    private static CancellationTokenSource? _stop;
    private static string _key = "";
    private static string? _character, _region;
    private static DateTime _started;
    private static long _kills, _deaths, _loot, _profit;
    private static bool _lootUnknown, _hasProfit, _showProfit, _showEconomy, _lossUnknown, _consumablesReported;
    private static long _gearLoss, _consumables;
    private static bool _showSounds, _showReplay, _showFame;
    private static long? _fame;
    private static bool _fameEstimated;
    private static string _soundEpoch = "";
    private static long _soundSequence;
    private static readonly Queue<LiveSound> Sounds = new();
    private static DateTime _lastKillUtc;
    private static int _killStreak;
    private static ReplayTicket? _replay;
    private static DateTime _lastReplayUtc;
    private sealed record LiveSound(long Sequence, string Kind, long At);
    private sealed record ReplayTicket(string Id, string Path, double Start, double End, DateTime CreatedUtc);

    private static ImortaisLootRules.LootKey? _lastPickup;
    private static readonly Dictionary<string, DateTime> Recent = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TradeAnalyticsValueService TradeValues = new();
    public static bool Running { get { lock (Gate) return _listener != null; } }
    public static string Url { get { lock (Gate) return _listener == null ? "" : $"http://127.0.0.1:{Port}/{_key}/overlay.html"; } }

    public static string ReplayUrl { get { lock (Gate) return _listener == null || !_showReplay ? "" : $"http://127.0.0.1:{Port}/{_key}/replay.html"; } }

    public static bool SoundsEnabled { get { lock (Gate) return _listener != null && _showSounds; } }

    public static bool Start(bool showProfit, bool showEconomy = false, bool showSounds = false, bool showReplay = false, bool showFame = false)
    {
        lock (Gate)
        {
            if (_listener != null) return false; // Changes require an explicit stop/start, preserving consent.
            TcpListener? listener = null;
            try
            {
                var keyPath = Path.Combine(ImortaisTelemetryConfig.DirectoryPath, "obs-overlay-key.txt");
                Directory.CreateDirectory(ImortaisTelemetryConfig.DirectoryPath);
                _key = File.Exists(keyPath) ? File.ReadAllText(keyPath).Trim() : "";
                if (_key.Length != 48 || !System.Text.RegularExpressions.Regex.IsMatch(_key, "^[0-9A-F]{48}$"))
                {
                    _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                    File.WriteAllText(keyPath, _key);
                }
                listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Server.ExclusiveAddressUse = true;
                listener.Start(8);
                _listener = listener;
                _stop = new CancellationTokenSource();
                _showProfit = showProfit;
                _showEconomy = showEconomy;
                _showSounds = showSounds;
                _showReplay = showReplay;
                _showFame = showFame;
                ImortaisEventBridge.LiveFameRequest = FameRequest;
                ImortaisEventBridge.LiveFameResult = SetFame;
                ResetLocked(null, null);
                var cancellation = _stop.Token;
                _ = Task.Run(() => ServeAsync(listener, cancellation));
                return true;
            }
            catch { listener?.Stop(); _listener = null; return false; }
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _stop?.Cancel();
            _listener?.Stop();
            _listener = null;
            _stop?.Dispose();
            _stop = null;
            _showSounds = _showReplay = _showFame = false;
            ResetLocked(null, null);
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            IdentifyLocked();
            // Keep duplicate suppression across a reset, so late copies cannot be counted again.
            _started = DateTime.UtcNow;
            _kills = _deaths = _loot = _profit = _gearLoss = _consumables = 0;
            _lootUnknown = _hasProfit = _lossUnknown = _consumablesReported = false;
            _fame = null; _fameEstimated = false;
            ResetMediaLocked();
        }
    }

    public static bool AddConsumableCost(long silver)
    {
        lock (Gate)
        {
            if (!_showEconomy || !IdentifyLocked() || silver < 0 || silver > 9007199254740991L - _consumables) return false;
            _consumables += silver;
            _consumablesReported = true;
            return true;
        }
    }

    private static void ResetLocked(string? player, string? region)
    {
        _character = player; _region = region; _started = DateTime.UtcNow;
        _kills = _deaths = _loot = _profit = 0;
        _gearLoss = _consumables = 0;
        _lootUnknown = _hasProfit = _lossUnknown = _consumablesReported = false;
        _fame = null; _fameEstimated = false;
        Recent.Clear();
        _lastPickup = null;
        ResetMediaLocked();
    }

    private static void ResetMediaLocked()
    {
        Sounds.Clear();
        _soundEpoch = Guid.NewGuid().ToString("N");
        _soundSequence = 0;
        _lastKillUtc = _lastReplayUtc = DateTime.MinValue;
        _killStreak = 0;
        _replay = null;
    }

    private static void SoundLocked(string kind)
    {
        if (!_showSounds) return;
        Sounds.Enqueue(new LiveSound(++_soundSequence, kind, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        while (Sounds.Count > 16) Sounds.Dequeue();
    }

    // The test only checks the OBS audio path, so it works with the game closed.
    // It never touches the counters.
    public static bool TestSound()
    {
        lock (Gate)
        {
            if (!_showSounds || _listener == null) return false;
            SoundLocked("test");
            return true;
        }
    }

    // Session kill fame: what ImortaisEventBridge should ask the War Room for, if anything.
    public static (string Player, DateTime SinceUtc)? FameRequest()
    {
        lock (Gate)
        {
            if (!_showFame || !IdentifyLocked() || string.IsNullOrWhiteSpace(_character)) return null;
            return (_character!, _started);
        }
    }

    // Accepted only for the same character and session it was asked for.
    public static void SetFame(string player, DateTime sinceUtc, long? fame, bool estimated)
    {
        lock (Gate)
        {
            if (!_showFame || _listener == null || sinceUtc != _started ||
                !string.Equals(player, _character, StringComparison.OrdinalIgnoreCase)) return;
            _fame = fame is >= 0 and <= 9007199254740991L ? fame : null;
            _fameEstimated = _fame != null && estimated;
        }
    }

    // Called only after an existing automatic personal-abate highlight is finalized.
    // No second encoder, file copy, upload, or directory scan.
    internal static void PublishSavedReplay(string path, DateTime eventUtc, double secondsBeforeEvent, double clipSeconds)
    {
        try
        {
            lock (Gate)
            {
                var now = DateTime.UtcNow;
                if (!_showReplay || _listener == null || !IdentifyLocked() ||
                    eventUtc < _started || eventUtc > now || now - eventUtc > TimeSpan.FromSeconds(90) ||
                    now - _lastReplayUtc < TimeSpan.FromSeconds(30)) return;
                if (!double.IsFinite(secondsBeforeEvent) || !double.IsFinite(clipSeconds) ||
                    secondsBeforeEvent < 0 || secondsBeforeEvent >= clipSeconds) return;
                var start = Math.Max(0, secondsBeforeEvent - 6);
                var end = Math.Min(clipSeconds, secondsBeforeEvent + 4);
                if (end - start < 2) return;
                var file = new FileInfo(path);
                if (!file.Exists || !file.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                    file.Length <= 0 || file.Length > 256L * 1024 * 1024) return;
                _replay = new ReplayTicket(Guid.NewGuid().ToString("N"), file.FullName, start, end, now);
                _lastReplayUtc = now;
            }
        }
        catch { /* Presentation must never interfere with saving the original clip. */ }
    }

    private static ReplayTicket? CurrentReplayLocked()
    {
        if (!_showReplay || _listener == null || _replay == null ||
            DateTime.UtcNow - _replay.CreatedUtc > TimeSpan.FromSeconds(45)) return null;
        return _replay;
    }

    private static byte[] ReplayState()
    {
        lock (Gate)
        {
            var ready = IdentifyLocked();
            var replay = ready ? CurrentReplayLocked() : null;
            return JsonSerializer.SerializeToUtf8Bytes(new { version = 1, updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ticket = replay == null ? null : new { id = replay.Id, start = replay.Start, end = replay.End } });
        }
    }

    // Region and player are read from the existing tracker, never from a pairing token.
    private static bool IdentifyLocked()
    {
        if (_listener == null || !ServiceLocator.IsServiceInDictionary<TrackingController>()) return false;
        var player = ServiceLocator.Resolve<TrackingController>().EntityController.LocalUserData?.Username;
        var region = PrivateMarketCapture.Region();
        if (string.IsNullOrWhiteSpace(player) || region == null) return false;
        if (!string.Equals(player, _character, StringComparison.OrdinalIgnoreCase) || region != _region) ResetLocked(player, region);
        return true;
    }

    private static bool FirstLocked(string key, TimeSpan window)
    {
        var now = DateTime.UtcNow;
        if (Recent.TryGetValue(key, out var last) && now - last < window) return false;
        if (Recent.Count >= 2048) Recent.Clear();
        Recent[key] = now;
        return true;
    }

    public static void Death(string? localPlayer, bool ownDeath, bool personalKill, string? victim, long victimId, long killerId, long? estimatedLoss = null)
    {
        try { lock (Gate)
        {
            if (!IdentifyLocked() || !string.Equals(localPlayer, _character, StringComparison.OrdinalIgnoreCase)
                || (!ownDeath && (!personalKill || string.IsNullOrWhiteSpace(victim)))) return;
            if (!FirstLocked($"death:{victimId}:{killerId}:{victim}", TimeSpan.FromSeconds(20))) return;
            if (ownDeath)
            {
                _deaths++;
                _killStreak = 0; _lastKillUtc = DateTime.MinValue;
                SoundLocked("death");
                if (estimatedLoss is not { } loss || loss < 0 || loss > 9007199254740991L - _gearLoss) _lossUnknown = true;
                else _gearLoss += loss;
            }
            else
            {
                _kills++;
                var now = DateTime.UtcNow;
                _killStreak = now - _lastKillUtc <= TimeSpan.FromSeconds(12) ? Math.Min(4, _killStreak + 1) : 1;
                _lastKillUtc = now;
                SoundLocked(_killStreak switch { 2 => "double", 3 => "triple", 4 => "multi", _ => "kill" });
            }
        } } catch { }
    }

    public static void Loot(string? player, string? from, int itemIndex, int quantity, double unitValue, DateTime pickupTime)
    {
        try { lock (Gate)
        {
            if (pickupTime < _started || !IdentifyLocked() || !string.Equals(player, _character, StringComparison.OrdinalIgnoreCase) || quantity <= 0) return;
            var pickup = new ImortaisLootRules.LootKey(player, from, itemIndex, quantity, pickupTime);
            if (ImortaisLootRules.IsSamePickup(_lastPickup, pickup)) return;
            _lastPickup = pickup;
            if (!FirstLocked($"loot:{player}:{from}:{itemIndex}:{quantity}:{pickupTime.Ticks}", TimeSpan.FromMinutes(1))) return;
            if (!double.IsFinite(unitValue) || unitValue <= 0 || unitValue * quantity > 9007199254740991d) { _lootUnknown = true; return; }
            _loot = checked(_loot + (long)Math.Round(unitValue * quantity));
        } } catch { }
    }

    // Like the original analytics' NetProfit, this is cashflow, not cost-basis profit.
    // Include only completed marketplace mail dated within this session; no pending requests or old mail.
    public static void CompletedMarketMail(StatisticsAnalysisTool.Trade.Trade trade, string? localPlayer)
    {
        try { lock (Gate)
        {
            if (!IdentifyLocked() || !_showProfit || !string.Equals(localPlayer, _character, StringComparison.OrdinalIgnoreCase)
                || trade.Type != TradeType.Mail || trade.MailType is not (MailType.MarketplaceBuyOrderFinished or MailType.MarketplaceSellOrderFinished)
                || trade.MailContent == null || trade.MailContent.UsedQuantity <= 0 || trade.MailContent.InternalTotalPriceWithoutTax <= 0 || trade.Id <= 0
                || trade.Ticks < _started.Ticks || trade.Ticks > DateTime.UtcNow.AddMinutes(1).Ticks) return;
            if (!FirstLocked($"mail:{trade.Id}", TimeSpan.FromDays(1))) return;
            var net = TradeValues.GetBreakdown(trade).NetProfit - trade.MailContent.TotalDistanceFee.IntegerValue;
            if (!double.IsFinite(net) || Math.Abs(net) > 9007199254740991d) return;
            _profit = checked(_profit + (long)Math.Round(net));
            _hasProfit = true;
        } } catch { }
    }

    private static byte[] State()
    {
        lock (Gate)
        {
            var ready = IdentifyLocked();
            var metrics = new Dictionary<string, long?> { ["kills"] = ready ? _kills : null, ["deaths"] = ready ? _deaths : null,
                ["loot"] = ready && !_lootUnknown ? _loot : null };
            if (_showProfit) metrics["profit"] = ready && _hasProfit ? _profit : null;
            if (_showFame) metrics["fame"] = ready ? _fame : null;
            if (_showEconomy)
            {
                metrics["gear"] = ready ? LiveGearEstimator.EstimateCurrentGear(
                    ServiceLocator.Resolve<TrackingController>()) : null;
                metrics["gearLoss"] = ready && !_lossUnknown ? _gearLoss : null;
                metrics["consumables"] = ready && _consumablesReported ? _consumables : null;
                metrics["result"] = ready ? LiveEconomyMath.Result(metrics["loot"], metrics["gearLoss"], metrics["consumables"]) : null;
            }
            return JsonSerializer.SerializeToUtf8Bytes(new { version = 1, updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                show = new { kills = true, deaths = true, fame = _showFame, loot = true, profit = _showProfit,
                    gear = _showEconomy, gearLoss = _showEconomy, consumables = _showEconomy, result = _showEconomy }, metrics,
                fameEstimated = _showFame && ready && _fameEstimated,
                // Real combat sounds are only queued while identified; the test sound also plays without the game.
                sound = _showSounds ? new { epoch = _soundEpoch, sequence = _soundSequence,
                    events = Sounds.Select(e => new { sequence = e.Sequence, kind = e.Kind, at = e.At }).ToArray() } : null });
        }
    }

    private static async Task ServeAsync(TcpListener listener, CancellationToken token)
    {
        // Keep the existing placar responsive while a browser reads a replay.
        var slots = new SemaphoreSlim(8, 8);
        while (!token.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(token);
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                _ = Task.Run(async () =>
                {
                    try { using (client) await RespondAsync(client, token); }
                    catch { /* Malformed/disconnected local client. */ }
                    finally { slots.Release(); }
                });
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { if (token.IsCancellationRequested) break; }
        }
    }

    private static async Task RespondAsync(TcpClient client, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var token = timeout.Token;
        using var stream = client.GetStream();
        var bytes = new List<byte>(1024);
        var one = new byte[1];
        while (bytes.Count < 8192 && await stream.ReadAsync(one.AsMemory(), token) > 0)
        {
            bytes.Add(one[0]);
            int n = bytes.Count;
            if (n >= 4 && bytes[n-4] == 13 && bytes[n-3] == 10 && bytes[n-2] == 13 && bytes[n-1] == 10) break;
        }
        var headers = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n");
        var request = headers[0].Split(' ');
        if (request.Length != 3 || request[0] != "GET" || !Array.Exists(headers, h => h.Equals($"Host: 127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase))) return;
        string route; lock (Gate) route = "/" + _key + "/";
        byte[] body; string type; string status = "200 OK";
        if (request[1] == route + "stats.json") { body = State(); type = "application/json"; }
        else if (request[1] == route + "replay.json") { body = ReplayState(); type = "application/json"; }
        else if (request[1].StartsWith(route + "clip/", StringComparison.Ordinal))
        {
            ReplayTicket? replay;
            lock (Gate) { replay = IdentifyLocked() ? CurrentReplayLocked() : null; }
            if (replay != null && request[1] == route + "clip/" + replay.Id)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await SendReplayAsync(stream, replay, headers, token);
                return;
            }
            body = []; type = "text/plain"; status = "404 Not Found";
        }
        else if (request[1] == route + "overlay.html" || request[1] == route + "overlay.js" ||
                 request[1] == route + "replay.html" || request[1] == route + "replay.js")
        {
            var file = request[1][route.Length..];
            using var asset = Assembly.GetExecutingAssembly().GetManifestResourceStream("WarRoomLive." + file);
            if (asset == null) { body = []; type = "text/plain"; status = "404 Not Found"; }
            else { using var memory = new MemoryStream(); await asset.CopyToAsync(memory, token); body = memory.ToArray(); type = file.EndsWith(".html") ? "text/html; charset=utf-8" : "text/javascript; charset=utf-8"; }
        }
        else { body = []; type = "text/plain"; status = "404 Not Found"; }
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(response.AsMemory(), token);
        await stream.WriteAsync(body.AsMemory(), token);
    }

    // Single byte range; never read the full recording into RAM. Token + opaque ticket
    // names just one newly saved clip, not the filesystem. Stops on cancellation.
    private static async Task SendReplayAsync(NetworkStream stream, ReplayTicket replay, string[] headers, CancellationToken token)
    {
        using var file = new FileStream(replay.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = file.Length;
        if (length <= 0 || length > 256L * 1024 * 1024) return;
        var range = Array.Find(headers, h => h.StartsWith("Range: ", StringComparison.OrdinalIgnoreCase));
        long start = 0, end = length - 1;
        bool partial = range != null;
        if (partial)
        {
            var value = range![7..];
            var parts = value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) ? value[6..].Split('-') : Array.Empty<string>();
            bool valid = parts.Length == 2;
            if (valid && parts[0].Length == 0)
            {
                valid = long.TryParse(parts[1], out var suffix) && suffix > 0;
                if (valid) start = Math.Max(0, length - suffix);
            }
            else if (valid)
            {
                valid = long.TryParse(parts[0], out start) && start >= 0 && start < length;
                if (valid && parts[1].Length != 0) valid = long.TryParse(parts[1], out end) && end >= start;
                end = Math.Min(end, length - 1);
            }
            if (!valid || start > end)
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{length}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), token);
                return;
            }
        }
        var remaining = end - start + 1;
        var contentRange = partial ? $"Content-Range: bytes {start}-{end}/{length}\r\n" : "";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(partial ? "206 Partial Content" : "200 OK")}\r\nContent-Type: video/mp4\r\nContent-Length: {remaining}\r\n{contentRange}Accept-Ranges: bytes\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n"), token);
        file.Position = start;
        var buffer = new byte[65536];
        while (remaining > 0)
        {
            lock (Gate) { if (CurrentReplayLocked()?.Id != replay.Id) return; }
            var count = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);
            if (count == 0) break;
            await stream.WriteAsync(buffer.AsMemory(0, count), token);
            remaining -= count;
        }
    }

}

