using System;
using System.IO;
using System.Text.Json;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal sealed record ApoReport(
    string Source, string Quality, string Machine, string Scenario, string Phase,
    double Duration, double Fps, double Low, double P99, double Peaks)
{
    internal static ApoReport Read(Stream input)
    {
        if (input.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("O relatório excede 32 MiB.");

        using var json = JsonDocument.Parse(input);
        var root = json.RootElement;
        if (root.GetProperty("schema").GetInt32() != 1)
            throw new InvalidDataException("Formato de relatório APO incompatível.");
        var metrics = root.GetProperty("metrics");
        return new ApoReport(
            Label(root, "source"), Label(root, "quality"), Label(root, "machine"),
            Label(root, "scenario"), Label(root, "phase"),
            Metric(metrics, "duration_s"), Metric(metrics, "fps_mean"),
            Metric(metrics, "fps_1pct_low"), Metric(metrics, "p99_ms"),
            Metric(metrics, "over_50ms_per_min", allowZero: true));
    }

    internal string Incompatibility(ApoReport other)
    {
        if (Phase != "antes" || other.Phase != "depois")
            return "Selecione relatórios nas fases antes e depois.";
        if (Machine != other.Machine || Source != other.Source ||
            Quality != other.Quality || Scenario != other.Scenario)
            return "Use a mesma máquina, cenário e fonte nas duas rodadas.";
        if (Math.Abs(other.Duration / Duration - 1) > 0.15)
            return "As durações diferem em mais de 15%.";
        return null;
    }

    private static string Label(JsonElement root, string name)
    {
        var value = root.GetProperty(name).GetString();
        return !string.IsNullOrWhiteSpace(value) && value.Length <= 240
            ? value : throw new InvalidDataException("Metadado inválido: " + name);
    }

    private static double Metric(JsonElement root, string name, bool allowZero = false)
    {
        var value = root.GetProperty(name).GetDouble();
        return double.IsFinite(value) && (value > 0 || allowZero && value == 0)
            ? value : throw new InvalidDataException("Métrica inválida: " + name);
    }
}
