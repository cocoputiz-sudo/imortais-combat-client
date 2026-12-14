using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;
using StatisticsAnalysisTool.Imortais.Highlights;
using StatisticsAnalysisTool.Imortais.Performance;
using StatisticsAnalysisTool.Localization;

static void Check(bool passed, string name)
{
    if (!passed)
        throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

Check(Marshal.SizeOf<WindowsDisplayModes.DisplayMode>() == 220, "DEVMODEW interop size");
Check(WindowsDisplayModes.IsProfile(1920, 800), "matches exact advertised mode");
Check(!WindowsDisplayModes.IsProfile(1920, 1080), "desktop resolution is not the requested mode");
Check(!WindowsDisplayModes.IsProfile(1919, 800), "approximate modes are rejected");

static ApoReport Load(string phase)
{
    var text = """
        {"schema":1,"source":"PresentMon/MsBetweenPresents","quality":"intervalos",
         "machine":"desktop","scenario":"cidade","phase":"PHASE",
         "metrics":{"duration_s":60,"fps_mean":95.2,"fps_1pct_low":29.5,"p99_ms":24.4,"over_50ms_per_min":0}}
        """.Replace("PHASE", phase);
    using var input = new MemoryStream(Encoding.UTF8.GetBytes(text));
    return ApoReport.Read(input);
}

var original = Load("antes");
var candidate = Load("depois");
Check(original.Peaks == 0 && original.Low == 29.5, "reads compatible APO 0.2 fields");
Check(original.Incompatibility(candidate) is null, "same workstation, scenario and source");
Check(original.Incompatibility(candidate with { Machine = "notebook" }) is not null, "rejects another PC");
Check(original.Incompatibility(candidate with { Source = "FFprobe/intervalo do vídeo VFR" }) is not null,
    "rejects a different source");
Check(original.Incompatibility(candidate with { Duration = 90 }) is not null, "rejects unequal durations");
Check(candidate.Incompatibility(original) is not null, "rejects reversed phases");

var scratch = Path.Combine(Path.GetTempPath(), "icc-apo-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
try
{
    var csv = Path.Combine(scratch, "presentmon.csv");
    var report = Path.Combine(scratch, "antes.json");
    using (var writer = File.CreateText(csv))
    {
        writer.WriteLine("Application,ProcessID,SwapChainAddress,MsBetweenPresents");
        writer.WriteLine("Albion-Online.exe,42,0x1,0");
        for (var frame = 0; frame < 3000; frame++)
            writer.WriteLine("Albion-Online.exe,42,0x1,20");
        writer.WriteLine("Albion-Online.exe,42,0x2,1000");
        writer.WriteLine("Other.exe,99,0x1,9999");
        writer.WriteLine("Other.exe,42,0x1,9999");
    }
    var captured = ApoBenchmark.Analyze(csv, 42, "Albion-Online.exe", "desktop", "cidade", "antes", report);
    Check(captured.Fps == 50 && captured.Low == 50 && captured.P99 == 20 && captured.Peaks == 0,
        "PresentMon stream makes exact native benchmark metrics");
    using var file = File.OpenRead(report);
    Check(ApoReport.Read(file) == captured, "native JSON remains importable");
}
finally
{
    Directory.Delete(scratch, recursive: true);
}

// Game localization keeps only the interface language and English.
const string xml = """
    <tmx><body>
      <tu tuid="@ITEM_A"><tuv xml:lang="EN-US"><seg>Sword</seg></tuv><tuv xml:lang="PT-BR"><seg>Espada</seg></tuv><tuv xml:lang="DE-DE"><seg>Schwert</seg></tuv></tu>
      <tu tuid="@ONLY_DE"><tuv xml:lang="DE-DE"><seg>Nur</seg></tuv></tu>
      <tu tuid="@EMPTY"><tuv xml:lang="EN-US"><seg></seg></tuv></tu>
    </body></tmx>
    """;
var keep = GameLocalizationStore.LanguagesToKeep("pt-BR", "en-US", null, "");
using (var xmlStream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
{
    var store = GameLocalizationStore.FromXmlAsync(xmlStream, keep).GetAwaiter().GetResult();
    Check(store.TryGet("pt-br", "@item_a", out var pt) && pt == "Espada", "reads kept language case-insensitively");
    Check(store.TryGet("EN-US", "@ITEM_A", out var en) && en == "Sword", "keeps English fallback");
    Check(!store.TryGet("DE-DE", "@ITEM_A", out _) && !store.HasLanguage("de-DE"), "drops other languages");
    Check(!store.TryGet("EN-US", "@ONLY_DE", out _), "keys only in dropped languages are absent");
    Check(!store.TryGet("EN-US", "@EMPTY", out _), "empty text counts as missing");
    Check(store.AllTranslations("@ITEM_A").Count == 2, "all kept translations of a key");
    Check(store.Count == 3, "entry count");
}
var units = new Dictionary<string, Dictionary<string, string>>
{
    ["@ITEM_A"] = new() { ["EN-US"] = "Sword", ["PT-BR"] = "Espada", ["DE-DE"] = "Schwert" }
};
var fromUnits = GameLocalizationStore.FromUnits(units, keep);
Check(fromUnits.TryGet("pt-BR", "@ITEM_A", out var unitPt) && unitPt == "Espada" && !fromUnits.HasLanguage("DE-DE"),
    "extractor data filtered the same way");
Check(!GameLocalizationStore.Empty.TryGet("en-US", "@ITEM_A", out _), "empty store");

// Replay buffer sized by bitrate with headroom, within 64-192 MiB.
var ringDuration = TimeSpan.FromSeconds(150);
Check(HighlightRingSizing.VideoRingBytes(6_000_000, ringDuration) == 140_625_000, "30 fps ring 6 Mbps x 150 s x 1.25");
Check(HighlightRingSizing.VideoRingBytes(8_000_000, ringDuration) == 187_500_000, "60 fps ring 8 Mbps x 150 s x 1.25");
Check(HighlightRingSizing.VideoRingBytes(20_000_000, ringDuration) == HighlightRingSizing.MaximumBytes, "capped at 192 MiB");
Check(HighlightRingSizing.VideoRingBytes(1_000_000, ringDuration) == HighlightRingSizing.MinimumBytes, "floor at 64 MiB");
Check(HighlightRingSizing.VideoRingBytes(0, ringDuration) == HighlightRingSizing.MaximumBytes, "invalid bitrate keeps old size");
