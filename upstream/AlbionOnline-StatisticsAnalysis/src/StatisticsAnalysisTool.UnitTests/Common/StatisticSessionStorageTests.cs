using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using ValueType = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.UnitTests.Common;

[TestFixture]
[NonParallelizable]
public class StatisticSessionStorageTests
{
    [Test]
    public async Task SaveAndLoad_WithMultipleSessions_UsesServerDataDirectory()
    {
        var testDirectory = CreateTestDirectory();

        try
        {
            using var _ = AppDataPaths.UseRuntimeBaseDirectoryForTests(testDirectory);
            AppDataPaths.SetActiveUserDataServer(ServerLocation.Europe);
            var statistics = CreateStatisticsWithSessions(2);
            var storage = new StatisticSessionStorage();

            var wasSaved = await storage.SaveSessionsAsync(
                statistics,
                statistics.Sessions.Select(x => x.Id).ToArray());

            wasSaved.Should().BeTrue();
            AppDataPaths.StatisticsDataDirectory.Should().Be(
                Path.Combine(testDirectory, "UserData-EUROPE", "Data"));
            Directory.GetFiles(AppDataPaths.StatisticsDataDirectory, "statistics-*.json")
                .Should().HaveCount(2);

            var loadedStatistics = await storage.LoadAsync(DateTime.UtcNow);

            loadedStatistics.Sessions.Should().HaveCount(2);
            loadedStatistics.Entries.Should().HaveCount(2);
            loadedStatistics.Entries.Should().OnlyContain(x => x.ClusterMode == ClusterMode.AvalonTunnel);
        }
        finally
        {
            Directory.Delete(testDirectory, true);
        }
    }

    [Test]
    public async Task Load_WithStatsJson_PreservesOriginalWithoutImportingDuplicates()
    {
        var testDirectory = CreateTestDirectory();

        try
        {
            using var _ = AppDataPaths.UseRuntimeBaseDirectoryForTests(testDirectory);
            AppDataPaths.SetActiveUserDataServer(ServerLocation.Asia);
            var legacyStatistics = CreateStatisticsWithSessions(1);
            var obsoleteFilePath = AppDataPaths.UserDataFile("Stats.json");
            await FileController.SaveAsync(
                legacyStatistics,
                obsoleteFilePath);
            var storage = new StatisticSessionStorage();

            var loadedStatistics = await storage.LoadAsync(DateTime.UtcNow);

            loadedStatistics.Sessions.Should().BeEmpty();
            loadedStatistics.Entries.Should().BeEmpty();
            Directory.GetFiles(AppDataPaths.StatisticsDataDirectory, "statistics-*.json")
                .Should().BeEmpty();
            File.Exists(obsoleteFilePath).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(testDirectory, true);
        }
    }

    [Test]
    public async Task SaveSessions_WithoutMatchingSession_DoesNotWriteEntries()
    {
        var testDirectory = CreateTestDirectory();

        try
        {
            using var _ = AppDataPaths.UseRuntimeBaseDirectoryForTests(testDirectory);
            AppDataPaths.SetActiveUserDataServer(ServerLocation.America);
            var sessionId = Guid.NewGuid();
            var statistics = new DashboardStatistics
            {
                Entries =
                [
                    new StatisticEntry
                    {
                        SessionId = sessionId,
                        OccurredAtUtc = DateTime.UtcNow,
                        ValueType = ValueType.Fame,
                        Value = 100
                    }
                ]
            };
            var storage = new StatisticSessionStorage();

            var wasSaved = await storage.SaveSessionsAsync(statistics, [sessionId]);

            wasSaved.Should().BeFalse();
            Directory.GetFiles(AppDataPaths.StatisticsDataDirectory, "statistics-*.json")
                .Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(testDirectory, true);
        }
    }

    [Test]
    public async Task DeleteSession_WithSavedSessions_DeletesOnlyRequestedSession()
    {
        var testDirectory = CreateTestDirectory();

        try
        {
            using var _ = AppDataPaths.UseRuntimeBaseDirectoryForTests(testDirectory);
            AppDataPaths.SetActiveUserDataServer(ServerLocation.Europe);
            var statistics = CreateStatisticsWithSessions(2);
            var deletedSessionId = statistics.Sessions[0].Id;
            var retainedSessionId = statistics.Sessions[1].Id;
            var storage = new StatisticSessionStorage();
            await storage.SaveSessionsAsync(
                statistics,
                statistics.Sessions.Select(x => x.Id).ToArray());

            var wasDeleted = storage.DeleteSession(deletedSessionId);

            wasDeleted.Should().BeTrue();
            Directory.GetFiles(AppDataPaths.StatisticsDataDirectory, "statistics-*.json")
                .Should().ContainSingle();

            var loadedStatistics = await storage.LoadAsync(DateTime.UtcNow);

            loadedStatistics.Sessions.Select(x => x.Id)
                .Should().Equal(retainedSessionId);
            loadedStatistics.Entries.Should().OnlyContain(x => x.SessionId == retainedSessionId);
        }
        finally
        {
            Directory.Delete(testDirectory, true);
        }
    }

    [Test]
    public void GetSessionFileName_WithSession_ContainsIdAndUtcStartTime()
    {
        var session = new StatisticSession
        {
            Id = Guid.Parse("8b2bbd48-51bc-46c9-a88d-d65ea887cb6a"),
            StartedAtUtc = new DateTime(2026, 8, 2, 13, 14, 15, DateTimeKind.Utc)
        };

        StatisticSessionStorage.GetSessionFileName(session).Should().Be(
            "statistics-8b2bbd4851bc46c9a88dd65ea887cb6a-20260802-131415.json");
    }

    [Test]
    public async Task SaveAndLoad_ChestRaritiesAndSessionRollover_ArePreserved()
    {
        var testDirectory = CreateTestDirectory();
        try
        {
            using var _ = AppDataPaths.UseRuntimeBaseDirectoryForTests(testDirectory);
            AppDataPaths.SetActiveUserDataServer(ServerLocation.America);
            var statistics = new DashboardStatistics();
            var now = DateTime.UtcNow;
            var previous = statistics.StartSession("MackNa", ServerLocation.America, now.AddHours(-2));
            foreach (var rarity in new[] { TreasureRarity.Common, TreasureRarity.Uncommon, TreasureRarity.Rare, TreasureRarity.Legendary })
                statistics.Add(new StatisticEntry
                {
                    SessionId = previous.Id, OccurredAtUtc = now.AddHours(-1),
                    ValueType = ValueType.LootedChest, Value = 1, TreasureRarity = rarity,
                    ClusterMode = ClusterMode.AvalonTunnel
                });
            foreach (var type in new[] { ValueType.Fame, ValueType.ReSpec, ValueType.Silver, ValueType.Might,
                         ValueType.Favor, ValueType.FactionPoints, ValueType.FactionStanding, ValueType.LootValue, ValueType.PlayerKill })
                statistics.Add(new StatisticEntry { SessionId = previous.Id, OccurredAtUtc = now.AddMinutes(-5), ValueType = type, Value = 1 });
            var next = statistics.BeginNewSession(now);
            next.Id.Should().NotBe(previous.Id);
            previous.EndedAtUtc.Should().Be(now);
            statistics.GetActiveSession().Id.Should().Be(next.Id);
            statistics.GetDashboardReferenceUtc(previous.Id, now.AddDays(1)).Should().Be(now);
            statistics.GetDashboardReferenceUtc(next.Id, now.AddDays(1)).Should().Be(now.AddDays(1));
            statistics.GetDashboardReferenceUtc(null, now.AddDays(1)).Should().Be(now.AddDays(1));
            var snapshot = statistics.CreateSnapshot(new HashSet<Guid> { previous.Id });
            snapshot.Sessions.Should().ContainSingle();
            snapshot.Entries.Should().HaveCount(13);
            var storage = new StatisticSessionStorage();
            (await storage.SaveSessionsAsync(snapshot, [previous.Id])).Should().BeTrue();
            var loaded = await storage.LoadAsync(now);
            loaded.Entries.Should().HaveCount(13);
            loaded.Entries.Where(e => e.ValueType == ValueType.LootedChest).Select(e => e.TreasureRarity)
                .Should().BeEquivalentTo(new[] { TreasureRarity.Common, TreasureRarity.Uncommon, TreasureRarity.Rare, TreasureRarity.Legendary });
            loaded.Sessions.Should().ContainSingle(s => s.Id == previous.Id);
            loaded.Entries.Should().Contain(e => e.ValueType == ValueType.FactionPoints);
            loaded.Entries.Should().Contain(e => e.ValueType == ValueType.Fame);
        }
        finally { Directory.Delete(testDirectory, true); }
    }

    private static DashboardStatistics CreateStatisticsWithSessions(int sessionCount)
    {
        var statistics = new DashboardStatistics();
        var start = DateTime.UtcNow.AddHours(-sessionCount);

        for (var i = 0; i < sessionCount; i++)
        {
            var session = statistics.StartSession(
                $"Character{i}",
                AppDataPaths.ActiveUserDataServerLocation,
                start.AddHours(i));
            statistics.Add(new StatisticEntry
            {
                SessionId = session.Id,
                OccurredAtUtc = start.AddHours(i).AddMinutes(5),
                ValueType = ValueType.Fame,
                Value = 100 + i,
                MapType = MapType.RandomDungeon,
                DungeonMode = DungeonMode.Solo,
                ClusterMode = ClusterMode.AvalonTunnel
            });
            statistics.EndActiveSession(start.AddHours(i).AddMinutes(30));
        }

        return statistics;
    }

    private static string CreateTestDirectory()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"statistics-sessions-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        return testDirectory;
    }
}
