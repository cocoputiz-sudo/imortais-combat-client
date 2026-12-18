using StatisticsAnalysisTool.Imortais;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
Check(LiveEconomyMath.Result(1000, 400, 100) == 500, "Positive combat result");
Check(LiveEconomyMath.Result(100, 400, 100) == -400, "Negative combat result");
Check(LiveEconomyMath.Result(100, null, 10) is null, "Unknown loss");
Check(LiveEconomyMath.Result(100, 0, null) is null, "Unknown consumables");
Check(LiveEconomyMath.Result(100, 0, 0) == 100, "Explicit zero");
Console.WriteLine("PASS: OBS session economy");
