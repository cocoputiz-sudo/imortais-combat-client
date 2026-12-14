using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using StatisticsAnalysisTool.Imortais.Performance;

static void Check(bool passed, string name)
{
    if (!passed)
        throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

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
