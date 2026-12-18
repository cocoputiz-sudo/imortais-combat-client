using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.IO;
using System.Net;
using System.Threading;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Trade.Market;

namespace StatisticsAnalysisTool.Imortais;

// A bounded, live-only queue; never includes a personal transaction, seller or buyer.
public static class PrivateMarketCapture
{
    private sealed record Order(string orderId, string itemId, string city, int quality, string side, long unitPrice, int quantity, long expiresAt);
    private sealed record Batch(string server, long observedAt, Order[] orders);
    private sealed record Pending(int Generation, Batch Batch);
    // Community contribution is independent of guild telemetry, device pairing,
    // local character identity and the user's personal transaction history.
    private const string Endpoint = "https://mercado.macknacloud.com.br/api/v1/market/observations/";
    private static readonly string ConsentPath = Path.Combine(ImortaisTelemetryConfig.DirectoryPath, "community-market-opt-in.flag");
    private static readonly object ConsentLock = new();
    private static int _enabled = ReadConsent() ? 1 : 0;
    private static int _generation;
    private static CancellationTokenSource _cancel = new();
    public static bool Enabled => Volatile.Read(ref _enabled) == 1;

    private static bool ReadConsent()
    {
        try { return File.Exists(ConsentPath) && File.ReadAllText(ConsentPath).Trim() == "1"; }
        catch { return false; }
    }

    public static void SetEnabled(bool enabled)
    {
        lock (ConsentLock)
        {
            if (enabled == Enabled) return;
            Volatile.Write(ref _enabled, enabled ? 1 : 0);
            Interlocked.Increment(ref _generation);
            var old = _cancel;
            _cancel = new CancellationTokenSource();
            old.Cancel();
            old.Dispose();
            try
            {
                if (enabled)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ConsentPath)!);
                    File.WriteAllText(ConsentPath, "1");
                }
                else File.Delete(ConsentPath);
                Volatile.Write(ref _status, enabled ? "Aguardando cotação. Abra o mercado no Albion." : "Desligado · nenhuma nova cotação será enviada.");
            }
            catch
            {
                if (enabled)
                {
                    Volatile.Write(ref _enabled, 0);
                    Volatile.Write(ref _status, "Não foi possível salvar o consentimento. Coleta desligada.");
                }
                else Volatile.Write(ref _status, "Coleta desligada nesta sessão. Não foi possível remover a preferência do disco.");
            }
        }
    }
    private static readonly Channel<Pending> Queue = Channel.CreateBounded<Pending>(new BoundedChannelOptions(16)
    { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest, AllowSynchronousContinuations = false });
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly Regex ItemPattern = new(@"^[A-Z0-9_]+(?:@[0-4])?$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Cities = new(StringComparer.Ordinal)
    { "Black Market", "Caerleon", "Bridgewatch", "Fort Sterling", "Lymhurst", "Martlock", "Thetford", "Brecilien" };
    private static string _status = Enabled ? "Aguardando cotação. Abra o mercado no Albion." : "Desligado · nenhuma cotação enviada.";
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

    public static void Observe(IEnumerable<AuctionEntry> entries, string side)
    {
        try
        {
            if (!Enabled || entries == null || (side != "buy" && side != "sell")) return;
            var generation = Volatile.Read(ref _generation);
            var region = Region();
            if (region == null) return;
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
            if (valid.Count > 0) Queue.Writer.TryWrite(new Pending(generation, new Batch(region, observed, valid.ToArray())));
        }
        catch { /* Quote collection must never interrupt gameplay tracking. */ }
    }

    private static async Task DrainAsync()
    {
        await foreach (var pending in Queue.Reader.ReadAllAsync())
        {
            try
            {
                if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pending.Batch.observedAt > 60000 || pending.Batch.server != Region()) continue;
                CancellationToken cancellation;
                lock (ConsentLock)
                {
                    if (!Enabled || pending.Generation != Volatile.Read(ref _generation)) continue;
                    cancellation = _cancel.Token;
                }
                // Only the normalized market batch goes to the community endpoint.
                // No Authorization header, character, guild, machine name or device ID.
                using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint + pending.Batch.server);
                req.Content = JsonContent.Create(pending.Batch);
                using var res = await Http.SendAsync(req, cancellation);
                if (!Enabled || pending.Generation != Volatile.Read(ref _generation)) continue;
                if (res.IsSuccessStatusCode)
                {
                    using var result = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancellation));
                    var accepted = result.RootElement.TryGetProperty("accepted", out var value) && value.TryGetInt32(out var count) ? count : 0;
                    Volatile.Write(ref _status, accepted > 0 ? "Última coleta enviada: " + DateTime.Now.ToString("HH:mm:ss") : "Nenhum item desta consulta está no catálogo do Craft.");
                }
                else
                {
                    Volatile.Write(ref _status, "Coleta indisponível (" + (int)res.StatusCode + ").");
                }
                // Bound contribution rate and back off without blocking capture.
                await Task.Delay(res.StatusCode == HttpStatusCode.TooManyRequests ? 30000 : res.IsSuccessStatusCode ? 2000 : 15000, cancellation);
            }
            catch (OperationCanceledException) { if (Enabled && pending.Generation == Volatile.Read(ref _generation)) Volatile.Write(ref _status, "Coleta temporariamente indisponível."); }
            catch { if (Enabled && pending.Generation == Volatile.Read(ref _generation)) { Volatile.Write(ref _status, "Coleta temporariamente indisponível."); await Task.Delay(15000); } }
        }
    }
}
