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
var profile = AlbionWindowGeometry.CenterProfile(fullHd, window, client);
Check(Marshal.SizeOf<PixelRect>() == 16, "RECT native layout");
Check(profile == new PixelRect(-8, 101, 1928, 939), "exact 1920 px client width with window borders");
Check(AlbionWindowGeometry.CenterProfile(new PixelRect(-2560, 0, 0, 1400), window, client)
    == new PixelRect(-2248, 281, -312, 1119), "negative secondary monitor coordinates");
Check(AlbionWindowGeometry.CenterProfile(new PixelRect(0, 0, 1919, 1080), window, client) is null,
    "monitor narrower than game client");
Check(AlbionWindowGeometry.CenterProfile(new PixelRect(0, 0, 2560, 820), window, client) is null,
    "insufficient height including title bar");
Check(AlbionWindowGeometry.CenterProfile(fullHd, window, new PixelRect(99, 100, 500, 500)) is null,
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
