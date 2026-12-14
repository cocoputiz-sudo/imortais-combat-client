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
var classic = AlbionWindowGeometry.Classic;
Check(WindowsDisplayModes.IsProfile(1920, 800, classic), "matches exact advertised mode");
Check(!WindowsDisplayModes.IsProfile(1920, 1080, classic), "desktop resolution is not the requested mode");
Check(!WindowsDisplayModes.IsProfile(1919, 800, classic), "approximate modes are rejected");
Check(WindowsDisplayModes.IsProfile(2560, 1066, new PixelSize(2560, 1066)), "proportional mode matches");

var window = new PixelRect(100, 100, 1140, 870);
var client = new PixelRect(108, 130, 1132, 862);
var fullHd = new PixelRect(0, 0, 1920, 1040);
Check(Marshal.SizeOf<PixelRect>() == 16, "RECT native layout");

// Target size keeps 2.40:1 and the monitor width when it fits.
Check(AlbionWindowGeometry.TargetSize(1920, 1000) == new PixelSize(1920, 800), "Full HD gives 1920 x 800");
Check(AlbionWindowGeometry.TargetSize(2560, 1353) == new PixelSize(2560, 1066), "1440p gives 2560 x 1066");
Check(AlbionWindowGeometry.TargetSize(3840, 2000) == new PixelSize(3840, 1600), "4K gives 3840 x 1600");
Check(AlbionWindowGeometry.TargetSize(1366, 690) == new PixelSize(1366, 568), "notebook 1366 keeps 2.40:1");
Check(AlbionWindowGeometry.TargetSize(3440, 1350) == new PixelSize(3240, 1350), "ultrawide limited by height");
Check(AlbionWindowGeometry.TargetSize(1280, 520) is null, "below minimum width after height limit");
Check(AlbionWindowGeometry.TargetSize(1024, 700) is null, "monitor narrower than minimum");
foreach (var width in new[] { 1280, 1366, 1600, 1920, 2560, 3440, 3840 })
{
    var size = AlbionWindowGeometry.TargetSize(width, 5000)!.Value;
    Check(size.Height % 2 == 0 && Math.Abs(size.Width / (double)size.Height - 2.4) < 0.01, $"even height and 2.40:1 at {width}");
}

var profile = AlbionWindowGeometry.FitProfile(fullHd, window, client);
Check(profile == new PixelRect(-8, 101, 1928, 939), "exact 1920 px client width with window borders");
var qhd = AlbionWindowGeometry.FitProfile(new PixelRect(0, 0, 2560, 1392), window, client);
Check(qhd == new PixelRect(-8, 144, 2568, 1248), "1440p with taskbar uses 2560 x 1066");
Check(AlbionWindowGeometry.FitProfile(new PixelRect(-2560, 0, 0, 1400), window, client)
    == new PixelRect(-2568, 148, 8, 1252), "negative secondary monitor coordinates");
Check(AlbionWindowGeometry.FitProfile(new PixelRect(0, 0, 1024, 768), window, client) is null,
    "monitor narrower than minimum");
Check(AlbionWindowGeometry.FitProfile(fullHd, window, new PixelRect(99, 100, 500, 500)) is null,
    "rejects inconsistent native bounds");

// Fixed 1920 x 800 choice: same field of view, fewer pixels.
Check(AlbionWindowGeometry.Choose(2560, 1353, classic) == classic, "fixed size on 1440p");
Check(AlbionWindowGeometry.Choose(1366, 690, classic) is null, "fixed size does not fit a notebook");
Check(AlbionWindowGeometry.FitProfile(new PixelRect(0, 0, 2560, 1392), window, client, classic)
    == new PixelRect(312, 277, 2248, 1115), "fixed size centered on 1440p");

// Display modes for the NVIDIA driver use the whole monitor and 8-pixel widths.
Check(AlbionWindowGeometry.DisplayModeSize(2560, 1440, null) == new PixelSize(2560, 1066), "1440p driver mode");
Check(AlbionWindowGeometry.DisplayModeSize(1920, 1080, null) == classic, "Full HD driver mode");
Check(AlbionWindowGeometry.DisplayModeSize(3840, 2160, null) == new PixelSize(3840, 1600), "4K driver mode");
Check(AlbionWindowGeometry.DisplayModeSize(3440, 1440, null) == new PixelSize(3440, 1432), "ultrawide driver mode");
Check(AlbionWindowGeometry.DisplayModeSize(1366, 768, null) == new PixelSize(1360, 566), "width aligned to 8");
Check(AlbionWindowGeometry.DisplayModeSize(2560, 1440, classic) == classic, "fixed driver mode");
Check(AlbionWindowGeometry.DisplayModeSize(1280, 720, classic) is null, "fixed driver mode too large");

// Arguments for the elevated collector survive Windows command-line parsing.
Check(WindowsCommandLine.Quote("--process_id", "42") == "--process_id 42", "plain arguments");
Check(WindowsCommandLine.Quote(@"C:\Users\Igor Perini\a.csv") == "\"C:\\Users\\Igor Perini\\a.csv\"", "path with space");
Check(WindowsCommandLine.Quote(@"C:\dir with space\") == "\"C:\\dir with space\\\\\"", "trailing backslash doubled");
Check(WindowsCommandLine.Quote("a\"b", "") == "\"a\\\"b\" \"\"", "quote escaped and empty argument kept");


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
