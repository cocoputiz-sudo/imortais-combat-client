namespace StatisticsAnalysisTool.Imortais;

public static class LiveEconomyMath
{
    // A missing price, ambiguous loss, or unreported cost is unknown, not zero.
    public static long? Result(long? loot, long? gearLoss, long? consumables)
    {
        if (loot is not { } l || gearLoss is not { } g || consumables is not { } c
            || l < 0 || g < 0 || c < 0) return null;
        var net = (decimal)l - g - c;
        return net is >= -9007199254740991m and <= 9007199254740991m ? (long)net : null;
    }
}
