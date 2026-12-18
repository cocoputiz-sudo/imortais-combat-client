using System;
using System.Collections.Generic;
using System.IO;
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

// An opt-in local source for OBS. No outbound connection, no remote endpoint, no ledger export.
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
    private static ImortaisLootRules.LootKey? _lastPickup;
    private static readonly Dictionary<string, DateTime> Recent = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TradeAnalyticsValueService TradeValues = new();
    public static bool Running { get { lock (Gate) return _listener != null; } }
    public static string Url { get { lock (Gate) return _listener == null ? "" : $"http://127.0.0.1:{Port}/{_key}/overlay.html"; } }

    public static bool Start(bool showProfit, bool showEconomy = false)
    {
        lock (Gate)
        {
            if (_listener != null) { _showProfit = showProfit; _showEconomy = showEconomy; return true; }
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
        Recent.Clear();
        _lastPickup = null;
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
                if (estimatedLoss is not { } loss || loss < 0 || loss > 9007199254740991L - _gearLoss) _lossUnknown = true;
                else _gearLoss += loss;
            }
            else _kills++;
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
            if (_showEconomy)
            {
                metrics["gear"] = ready ? PersonalActivityHistory.EstimateCurrentGear(
                    ServiceLocator.Resolve<TrackingController>()) : null;
                metrics["gearLoss"] = ready && !_lossUnknown ? _gearLoss : null;
                metrics["consumables"] = ready && _consumablesReported ? _consumables : null;
                metrics["result"] = ready ? LiveEconomyMath.Result(metrics["loot"], metrics["gearLoss"], metrics["consumables"]) : null;
            }
            return JsonSerializer.SerializeToUtf8Bytes(new { version = 1, updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                show = new { kills = true, deaths = true, loot = true, profit = _showProfit,
                    gear = _showEconomy, gearLoss = _showEconomy, consumables = _showEconomy, result = _showEconomy }, metrics });
        }
    }

    private static async Task ServeAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { using var client = await listener.AcceptTcpClientAsync(token); await RespondAsync(client, token); }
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
        else if (request[1] == route + "overlay.html" || request[1] == route + "overlay.js")
        {
            var file = request[1].EndsWith(".html", StringComparison.Ordinal) ? "overlay.html" : "overlay.js";
            using var asset = Assembly.GetExecutingAssembly().GetManifestResourceStream("WarRoomLive." + file);
            if (asset == null) { body = []; type = "text/plain"; status = "404 Not Found"; }
            else { using var memory = new MemoryStream(); await asset.CopyToAsync(memory, token); body = memory.ToArray(); type = file.EndsWith(".html") ? "text/html; charset=utf-8" : "text/javascript; charset=utf-8"; }
        }
        else { body = []; type = "text/plain"; status = "404 Not Found"; }
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(response.AsMemory(), token);
        await stream.WriteAsync(body.AsMemory(), token);
    }
}
