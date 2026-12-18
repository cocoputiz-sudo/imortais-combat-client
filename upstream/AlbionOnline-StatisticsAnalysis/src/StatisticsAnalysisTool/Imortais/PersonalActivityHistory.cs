#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Manager;

namespace StatisticsAnalysisTool.Imortais;

public static class PersonalActivityHistory
{
    public static string DirectoryPath => Path.Combine(AppDataPaths.RuntimeBaseDirectory, "personal-history");
    public static PersonalActivityLedger Ledger { get; } = new(DirectoryPath);
    private static readonly object Gate = new();
    private static ActivityProfile? _previousProfile;
    private static ImortaisLootRules.LootKey? _lastPickup;
    private static readonly Dictionary<string, DateTime> RecentDeaths = new(StringComparer.OrdinalIgnoreCase);

    public static ActivityProfile? CurrentProfile()
    {
        if (!ServiceLocator.IsServiceInDictionary<TrackingController>()) return null;
        var player = ServiceLocator.Resolve<TrackingController>().EntityController.LocalUserData?.Username;
        var region = PrivateMarketCapture.Region();
        return string.IsNullOrWhiteSpace(player) || region == null ? null : new ActivityProfile(region, player.Trim());
    }

    private static ActivityProfile? Match(string? name)
    {
        var profile = CurrentProfile();
        return profile != null && string.Equals(profile.Player, name?.Trim(), StringComparison.OrdinalIgnoreCase) ? profile : null;
    }

    private static void SelectProfile(ActivityProfile profile)
    {
        if (_previousProfile == profile) return;
        _previousProfile = profile;
        _lastPickup = null;
        RecentDeaths.Clear();
    }

    public static void Loot(string? player, string? from, int itemIndex, int quantity, Item? item, DateTime pickup)
    {
        try
        {
            var profile = Match(player);
            if (profile == null || quantity <= 0) return;
            lock (Gate)
            {
                SelectProfile(profile);
                var key = new ImortaisLootRules.LootKey(player, from, itemIndex, quantity, pickup);
                if (ImortaisLootRules.IsSamePickup(_lastPickup, key)) return;
                _lastPickup = key;
                long? estimate = null;
                var unit = item?.AverageEstMarketValue ?? 0;
                if (unit > 0 && unit <= long.MaxValue / quantity) estimate = unit * quantity;
                Ledger.Append(new PersonalActivityEntry(new DateTimeOffset(DateTime.SpecifyKind(pickup, DateTimeKind.Utc)), profile,
                    "Saque", item?.LocalizedName ?? $"Item #{itemIndex}", quantity, estimate, from));
            }
        }
        catch { /* A falha de histórico não pode interromper a captura de combate. */ }
    }

    public static void Chest(string? player, string rarity, string type)
    {
        try
        {
            var profile = Match(player);
            var detail = rarity switch
            {
                "Common" => "Comum (verde)",
                "Uncommon" => "Incomum (azul)",
                "Rare" => "Raro (roxo)",
                "Legendary" => "Lendário (dourado)",
                _ => "Raridade desconhecida"
            };
            if (profile != null) Ledger.Append(new PersonalActivityEntry(DateTimeOffset.UtcNow, profile, "Baú", detail, 1, null, type));
        }
        catch { }
    }

    public static long? EstimateCurrentGear(TrackingController tracking)
    {
        try { return EstimateGear(tracking.EntityController.GetLastLocalCharacterEquipment()); }
        catch { return null; }
    }

    public static long? EstimateGear(CharacterEquipment? equipment)
    {
        try
        {
            if (equipment == null || equipment.MainHand <= 0 || equipment.Head <= 0 || equipment.Chest <= 0 || equipment.Shoes <= 0) return null;
            long total = 0;
            foreach (var index in new[] { equipment.MainHand, equipment.OffHand, equipment.Head, equipment.Chest,
                     equipment.Shoes, equipment.Bag, equipment.Cape, equipment.Mount }.Where(i => i > 0))
            {
                var price = ItemController.GetItemByIndex(index)?.AverageEstMarketValue ?? 0;
                if (price <= 0) return null;
                total = checked(total + price);
            }
            return total <= 9007199254740991L ? total : null;
        }
        catch { return null; }
    }

    public static long? EstimateDeathLoss(long? gear)
    {
        var cluster = ClusterController.CurrentCluster;
        if (cluster == null || !cluster.ClusterInfoFullyAvailable) return null;
        if (cluster.MapType is not (MapType.Unknown or MapType.StaticDungeon)) return null;
        if (cluster.ClusterMode is ClusterMode.Black or ClusterMode.Red or ClusterMode.AvalonTunnel) return gear;
        if (cluster.ClusterMode is ClusterMode.Yellow or ClusterMode.SafeArea or ClusterMode.Island) return 0;
        return null;
    }

    public static void Death(string? player, bool ownDeath, bool personalKill, string? victim, string? killer,
        long victimId, long killerId, long? gear, long? loss)
    {
        try
        {
            var profile = Match(player);
            if (profile == null || (!ownDeath && (!personalKill || string.IsNullOrWhiteSpace(victim)))) return;
            lock (Gate)
            {
                SelectProfile(profile);
                var key = $"{victimId}:{killerId}:{victim}";
                var now = DateTime.UtcNow;
                if (RecentDeaths.TryGetValue(key, out var previous) && now - previous < TimeSpan.FromSeconds(20)) return;
                if (RecentDeaths.Count >= 2048) RecentDeaths.Clear();
                RecentDeaths[key] = now;
                Ledger.Append(new PersonalActivityEntry(DateTimeOffset.UtcNow, profile, ownDeath ? "Morte" : "Abate",
                    (ownDeath ? killer : victim) ?? "Desconhecido", 1, ownDeath ? loss : null,
                    ClusterController.GetCurrentClusterDisplayName(), ownDeath ? gear : null));
            }
        }
        catch { }
    }
}
