#nullable enable
using System;
using System.Linq;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Manager;

namespace StatisticsAnalysisTool.Imortais;

// OBS only: estimates, not a second persistent statistics store.
public static class LiveGearEstimator
{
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

}
