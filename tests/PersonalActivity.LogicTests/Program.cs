using StatisticsAnalysisTool.Imortais;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var directory = Path.Combine(Path.GetTempPath(), "icc-history-test-" + Guid.NewGuid());
try
{
    var player = new ActivityProfile("west", "MackNa");
    var other = new ActivityProfile("west", "Other");
    var europe = new ActivityProfile("europe", "MackNa");
    var now = DateTimeOffset.UtcNow;
    var ledger = new PersonalActivityLedger(directory);
    ledger.Append(new(now.AddDays(-40), player, "Saquê", "Old", 1, 100));
    ledger.Append(new(now, player, "Saque", "Item", 3, 300));
    ledger.Append(new(now, player, "Baú", "Rare", 1, null));
    ledger.Append(new(now, other, "Saque", "Other player", 1, 1));
    ledger.Append(new(now, europe, "Saque", "Other region", 1, 1));
    await ledger.FlushAsync();
    Check(ledger.Errors == 0, "Failed to persist initial records");
    var reopened = new PersonalActivityLedger(directory);
    Check(reopened.Profiles().Count == 3, "Character and region must be isolated");
    Check(reopened.Read(player, DateTimeOffset.MinValue).Count() == 3, "History must survive reopening");
    var recent = reopened.Read(player, now.AddDays(-30)).ToArray();
    Check(recent.Length == 2 && recent[1].EstimatedSilver == null, "Period filters and missing prices");
    // A power loss may interrupt a final record. A later append must not lose otherwise valid history.
    var file = Directory.GetFiles(directory, "*.ndjson")
        .Single(p => File.ReadAllText(p).Contains("\"Detail\":\"Item\""));
    await File.AppendAllTextAsync(file, "{broken");
    reopened.Append(new(now, player, "Abate", "Victim", 1, null));
    await reopened.FlushAsync();
    Check(reopened.Read(player, DateTimeOffset.MinValue).Count() == 4, "Recover after truncated append");
    Check(LiveEconomyMath.Result(1000, 400, 100) == 500, "Positive combat result");
    Check(LiveEconomyMath.Result(100, 400, 100) == -400, "Negative combat result");
    Check(LiveEconomyMath.Result(100, null, 10) is null, "Unknown loss must not become zero");
    Check(LiveEconomyMath.Result(100, 0, null) is null, "Unknown consumables");
    Check(LiveEconomyMath.Result(100, 0, 0) == 100, "Explicit zero");
    Console.WriteLine("PASS: durable personal activity, identity isolation, date filters, truncated-record recovery and estimated combat result");
}
finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
