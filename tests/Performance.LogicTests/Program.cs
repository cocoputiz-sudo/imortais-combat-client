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
