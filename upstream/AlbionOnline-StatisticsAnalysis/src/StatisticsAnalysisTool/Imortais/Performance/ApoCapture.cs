using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal static class ApoCapture
{
    internal static readonly string DirectoryPath = Path.Combine(
        ImortaisTelemetryConfig.DirectoryPath, "Diagnostics", "APO");

    internal static string NewFile(string prefix, string extension)
    {
        Directory.CreateDirectory(DirectoryPath);
        return Path.Combine(DirectoryPath, $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.{extension}");
    }

    internal static async Task<(ApoReport Report, string Path)> RecordAsync(
        string scenario, string phase, CancellationToken cancellation)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "APO", "PresentMon.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("O coletor PresentMon está ausente. Use o instalador completo do Combat Client.");
        var games = Process.GetProcessesByName(AlbionGameProcessMonitor.AlbionGameProcessName);
        int pid;
        try
        {
            var visible = games.Where(game => game.MainWindowHandle != IntPtr.Zero).ToArray();
            if (visible.Length != 1)
                throw new InvalidOperationException("Abra uma única janela do Albion antes de iniciar a captura.");
            pid = visible[0].Id;
        }
        finally
        {
            foreach (var game in games)
                game.Dispose();
        }

        var csv = NewFile(phase, "csv");
        var output = Path.ChangeExtension(csv, "json");
        var session = "ICC-APO-" + Guid.NewGuid().ToString("N");
        using var sessionLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        sessionLimit.CancelAfter(TimeSpan.FromSeconds(85));
        using var collector = Start(executable,
            "--process_id", pid.ToString(CultureInfo.InvariantCulture), "--session_name", session,
            "--output_file", csv, "--delay", "5", "--timed", "60", "--terminate_after_timed",
            "--v1_metrics");

        var stdout = collector.StandardOutput.ReadToEndAsync();
        var stderr = collector.StandardError.ReadToEndAsync();
        try
        {
            await collector.WaitForExitAsync(sessionLimit.Token).ConfigureAwait(false);
            var detail = await stderr.ConfigureAwait(false);
            await stdout.ConfigureAwait(false);
            if (collector.ExitCode != 0 || !File.Exists(csv))
                throw new InvalidOperationException("PresentMon não concluiu a sessão ETW. " + detail.Trim());
        }
        catch (OperationCanceledException)
        {
            await StopSessionAsync(executable, collector, session).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException("A captura superou o tempo limite e foi interrompida.");
        }

        cancellation.ThrowIfCancellationRequested();
        var report = ApoBenchmark.Analyze(csv, pid, AlbionGameProcessMonitor.AlbionGameProcessName + ".exe",
            Environment.MachineName, scenario, phase, output);
        return (report, output);
    }

    internal static Process Start(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new InvalidOperationException("Falha ao abrir o coletor.");
    }

    private static async Task StopSessionAsync(string executable, Process collector, string session)
    {
        try
        {
            using var stop = Start(executable, "--session_name", session, "--terminate_existing_session");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await stop.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            finally
            {
                if (!stop.HasExited)
                    stop.Kill();
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            Serilog.Log.Warning(error, "APO ETW session stop did not complete");
        }
        try
        {
            if (!collector.HasExited)
                collector.Kill();
        }
        catch (InvalidOperationException) { }
    }
}
