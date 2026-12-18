#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Imortais;

public sealed record ActivityProfile(string Region, string Player)
{
    public override string ToString() => $"{Player} · {Region}";
}

public sealed record PersonalActivityEntry(DateTimeOffset AtUtc, ActivityProfile Profile, string Kind, string Detail,
    int Quantity, long? EstimatedSilver, string? Source = null, long? GearAtDeath = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string When => AtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss");
    [System.Text.Json.Serialization.JsonIgnore]
    public string ValueText => EstimatedSilver?.ToString("N0") ?? "—";
    [System.Text.Json.Serialization.JsonIgnore]
    public string GearText => GearAtDeath?.ToString("N0") ?? "—";
}

// Local, append-only archive. Neither reset, pairing nor changing map clears it.
// A single bounded writer keeps filesystem work away from the packet thread.
public sealed class PersonalActivityLedger
{
    private sealed record Write(PersonalActivityEntry? Entry, TaskCompletionSource<bool>? Barrier = null);
    private readonly string _directory;
    private readonly Channel<Write> _writes = Channel.CreateBounded<Write>(new BoundedChannelOptions(8192)
    { SingleReader = true, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false });
    private long _errors;
    public long Errors => Interlocked.Read(ref _errors);

    public PersonalActivityLedger(string directory)
    {
        _directory = directory;
        _ = Task.Run(DrainAsync);
    }

    private string PathFor(ActivityProfile profile)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            profile.Region.ToLowerInvariant() + "\n" + profile.Player.Trim().ToUpperInvariant())));
        return Path.Combine(_directory, key + ".ndjson");
    }

    public void Append(PersonalActivityEntry entry)
    {
        if (!_writes.Writer.TryWrite(new Write(entry))) Interlocked.Increment(ref _errors);
    }

    public async Task FlushAsync()
    {
        var barrier = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _writes.Writer.WriteAsync(new Write(null, barrier)).ConfigureAwait(false);
        await barrier.Task.ConfigureAwait(false);
    }

    private async Task DrainAsync()
    {
        await foreach (var write in _writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (write.Barrier != null) { write.Barrier.TrySetResult(true); continue; }
            if (write.Entry is not { } entry) continue;
            try
            {
                Directory.CreateDirectory(_directory);
                // Leading newline isolates a truncated last line from a crash.
                await using var stream = new FileStream(PathFor(entry.Profile), FileMode.Append, FileAccess.Write, FileShare.Read);
                var bytes = Encoding.UTF8.GetBytes("\n" + JsonSerializer.Serialize(entry) + "\n");
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
            catch { Interlocked.Increment(ref _errors); }
        }
    }

    private static IEnumerable<PersonalActivityEntry> ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            PersonalActivityEntry? row;
            try { row = JsonSerializer.Deserialize<PersonalActivityEntry>(line); }
            catch (JsonException) { continue; }
            if (row?.Profile != null && !string.IsNullOrWhiteSpace(row.Profile.Player)) yield return row;
        }
    }

    public IReadOnlyList<ActivityProfile> Profiles()
    {
        if (!Directory.Exists(_directory)) return Array.Empty<ActivityProfile>();
        return Directory.EnumerateFiles(_directory, "*.ndjson")
            .Select(p => ReadFile(p).FirstOrDefault()?.Profile)
            .OfType<ActivityProfile>().OrderBy(p => p.Player).ThenBy(p => p.Region).ToArray();
    }

    public IEnumerable<PersonalActivityEntry> Read(ActivityProfile profile, DateTimeOffset since)
    {
        var path = PathFor(profile);
        if (!File.Exists(path)) return Array.Empty<PersonalActivityEntry>();
        return ReadFile(path).Where(e => e.AtUtc >= since
            && string.Equals(e.Profile.Player, profile.Player, StringComparison.OrdinalIgnoreCase)
            && e.Profile.Region == profile.Region);
    }
}
