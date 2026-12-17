using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.Trade.Market;

namespace StatisticsAnalysisTool.Imortais;

// A bounded, live-only queue; never includes a personal transaction, seller or buyer.
public static class PrivateMarketCapture
{
    internal sealed record Route(string Url, string Key, string Device, string Player);
    private sealed record Order(string orderId, string itemId, string city, int quality, string side, long unitPrice, int quantity, long expiresAt);
    private sealed record Batch(string server, long observedAt, Order[] orders);
    private sealed record Pending(Route Route, Batch Batch);
    private static readonly Channel<Pending> Queue = Channel.CreateBounded<Pending>(new BoundedChannelOptions(16)
    { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest, AllowSynchronousContinuations = false });
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly Regex ItemPattern = new(@"^[A-Z0-9_]+(?:@[0-4])?$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Cities = new(StringComparer.Ordinal)
    { "Black Market", "Caerleon", "Bridgewatch", "Fort Sterling", "Lymhurst", "Martlock", "Thetford", "Brecilien" };
    private static string _status = "Aguardando cotação.";
    public static string Status => System.Threading.Volatile.Read(ref _status);

    static PrivateMarketCapture() { _ = Task.Run(DrainAsync); }

    internal static string? Region()
    {
        if (!ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>()) return null;
        var detection = ServiceLocator.Resolve<AlbionServerDetectionService>();
        if (DateTime.UtcNow - detection.LastServerPacketReceivedUtc > TimeSpan.FromSeconds(20)) return null;
        return detection.CurrentServerLocation switch
        {
            ServerLocation.America => "west", ServerLocation.Europe => "europe", ServerLocation.Asia => "east", _ => null
        };
    }

    public static void Observe(TrackingController tracking, IEnumerable<AuctionEntry> entries, string side)
    {
        try
        {
            var player = tracking.EntityController.LocalUserData?.Username;
            var route = ImortaisEventBridge.GetPrivateMarketRoute(player);
            var region = Region();
            if (route == null || region == null || entries == null) return;
            var observed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var cluster = StatisticsAnalysisTool.Cluster.ClusterController.CurrentCluster?.Index;
            var valid = new List<Order>();
            foreach (var entry in entries.Take(500))
            {
                if (entry == null || entry.Id <= 0 || entry.IsFinished || entry.Amount <= 0 || entry.QualityLevel is < 1 or > 5 || entry.EnchantmentLevel is < 0 or > 4) continue;
                var item = entry.ItemTypeId;
                if (string.IsNullOrWhiteSpace(item) || item.Length > 98 || !ItemPattern.IsMatch(item)) continue;
                if (!item.Contains('@') && entry.EnchantmentLevel > 0) item += "@" + entry.EnchantmentLevel.ToString(CultureInfo.InvariantCulture);
                else if (item.Contains('@') && !item.EndsWith("@" + entry.EnchantmentLevel.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)) continue;
                // Explicit location when present. Do not infer Black Market versus Caerleon from a shared cluster.
                var explicitLocation = entry.LocationId?.ValueKind switch
                {
                    JsonValueKind.String => entry.LocationId.Value.GetString(),
                    JsonValueKind.Number => entry.LocationId.Value.GetRawText(),
                    _ => null
                };
                var location = (explicitLocation ?? cluster ?? "").GetMarketLocationByLocationNameOrId();
                if (explicitLocation == null && (location is MarketLocation.CaerleonMarket or MarketLocation.BlackMarket)) continue;
                if (!Locations.ParameterNames.TryGetValue(location, out var city) || !Cities.Contains(city)) continue;
                var price = Convert.ToInt64(FixPoint.FromInternalValue(entry.UnitPriceSilver).IntegerValue);
                var expires = new DateTimeOffset(entry.Expires.Kind == DateTimeKind.Local ? entry.Expires.ToUniversalTime() : DateTime.SpecifyKind(entry.Expires, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
                if (price <= 0 || price > 9007199254740991L || expires <= observed || expires > observed + 32L * 86400000) continue;
                valid.Add(new Order(entry.Id.ToString(CultureInfo.InvariantCulture), item, city, entry.QualityLevel, side, price, entry.Amount, expires));
            }
            if (valid.Count > 0) Queue.Writer.TryWrite(new Pending(route, new Batch(region, observed, valid.ToArray())));
        }
        catch { /* Quote collection must never interrupt gameplay tracking. */ }
    }

    private static async Task DrainAsync()
    {
        await foreach (var pending in Queue.Reader.ReadAllAsync())
        {
            try
            {
                var r = pending.Route;
                if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pending.Batch.observedAt > 60000 || pending.Batch.server != Region()) continue;
                // Recheck current character and active guild pairing before sending queued data.
                if (!ServiceLocator.IsServiceInDictionary<TrackingController>()) continue;
                var player = ServiceLocator.Resolve<TrackingController>().EntityController.LocalUserData?.Username;
                if (r != ImortaisEventBridge.GetPrivateMarketRoute(player)) continue;
                using var req = new HttpRequestMessage(HttpMethod.Post, r.Url + "/api/telemetry/market-observations");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", r.Key);
                req.Content = JsonContent.Create(new { deviceId = r.Device, playerName = r.Player, batch = pending.Batch });
                using var res = await Http.SendAsync(req);
                System.Threading.Volatile.Write(ref _status, res.IsSuccessStatusCode ? "Último envio: " + DateTime.Now.ToString("HH:mm:ss") : "Envio indisponível (" + (int)res.StatusCode + ").");
            }
            catch { System.Threading.Volatile.Write(ref _status, "Envio indisponível."); }
        }
    }
}
