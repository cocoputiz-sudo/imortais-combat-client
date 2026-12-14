using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal static class ApoBenchmark
{
    internal static ApoReport Analyze(string csv, int pid, string executable, string machine, string scenario, string phase, string output)
    {
        using var file = File.OpenRead(csv);
        if (file.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("A captura ultrapassa 64 MiB.");

        using var parser = new TextFieldParser(file);
        parser.SetDelimiters(",");
        var headers = parser.ReadFields() ?? [];
        var application = Array.IndexOf(headers, "Application");
        var process = Array.IndexOf(headers, "ProcessID");
        var chain = Array.IndexOf(headers, "SwapChainAddress");
        var frametime = Array.IndexOf(headers, "MsBetweenPresents");
        if (application < 0 || process < 0 || chain < 0 || frametime < 0)
            throw new InvalidDataException("O PresentMon não gerou colunas de frametime compatíveis.");

        var target = pid.ToString(CultureInfo.InvariantCulture);
        var streams = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
        while (!parser.EndOfData)
        {
            var row = parser.ReadFields();
            if (row is null || row.Length != headers.Length || row[process] != target ||
                !string.Equals(Path.GetFileName(row[application]), executable, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(row[chain]))
                continue;

            if (!streams.TryGetValue(row[chain], out var list))
                streams[row[chain]] = list = [];

            var valid = double.TryParse(row[frametime], NumberStyles.Float,
                CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value > 0;
            list.Add(valid ? value : double.NaN);
        }

        var ranked = streams.OrderByDescending(item => item.Value.Count).ToArray();
        if (ranked.Length == 0)
            throw new InvalidDataException("Nenhum quadro do Albion foi registrado. Mantenha o jogo aberto e em foco.");
        if (ranked.Length > 1 && ranked[0].Value.Count < 3L * ranked[1].Value.Count)
            throw new InvalidDataException("A captura tem múltiplas sequências de quadros relevantes. Feche as janelas extras e repita.");
        var ordered = ranked[0].Value.Skip(double.IsNaN(ranked[0].Value[0]) ? 1 : 0).ToArray();
        if (ordered.Length < 100 || ordered.Any(value => !double.IsFinite(value)))
            throw new InvalidDataException("A sequência tem poucos quadros ou contém intervalos inválidos.");

        var seconds = ordered.Sum() / 1000;
        if (seconds < 45 || seconds > 70)
            throw new InvalidDataException("A janela medida foi incompleta. Repita a captura de 60 segundos com o jogo em foco.");

        var sorted = ordered.Order().ToArray();
        double Quantile(double q) => sorted[(int)Math.Ceiling(q * sorted.Length) - 1];
        double Peaks(double threshold) => sorted.Count(value => value > threshold) * 60 / seconds;
        var result = new ApoReport("PresentMon/MsBetweenPresents", "intervalos de apresentação do aplicativo",
            machine, scenario, phase, seconds, sorted.Length / seconds,
            1000 / sorted.TakeLast((sorted.Length + 99) / 100).Average(), Quantile(0.99), Peaks(50));
        var metrics = new Dictionary<string, double>
        {
            ["frames"] = sorted.Length,
            ["duration_s"] = seconds,
            ["fps_mean"] = result.Fps,
            ["fps_1pct_low"] = result.Low,
            ["p50_ms"] = Quantile(0.50),
            ["p95_ms"] = Quantile(0.95),
            ["p99_ms"] = result.P99,
            ["max_ms"] = sorted[^1],
            ["over_33.33ms_per_min"] = Peaks(33.33),
            ["over_50ms_per_min"] = result.Peaks,
            ["over_100ms_per_min"] = Peaks(100)
        };
        using var report = File.Open(output, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(report, new
        {
            schema = 1, source = result.Source, quality = result.Quality, machine, scenario, phase,
            stream = new { pid = target, swapchain = ranked[0].Key }, metrics, frametimes_ms = ordered
        });
        return result;
    }
}
