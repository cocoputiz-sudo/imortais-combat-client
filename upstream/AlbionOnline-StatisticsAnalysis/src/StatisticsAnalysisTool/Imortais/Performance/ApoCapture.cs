using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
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
        string[] arguments =
        [
            "--process_id", pid.ToString(CultureInfo.InvariantCulture), "--session_name", session,
            "--output_file", csv, "--delay", "5", "--timed", "60", "--terminate_after_timed",
            "--terminate_on_proc_exit", "--v1_metrics"
        ];

        if (IsElevated())
            await RunAttachedAsync(executable, arguments, session, csv, cancellation).ConfigureAwait(false);
        else
            await RunElevatedAsync(executable, arguments, csv, cancellation).ConfigureAwait(false);

        cancellation.ThrowIfCancellationRequested();
        var report = ApoBenchmark.Analyze(csv, pid, AlbionGameProcessMonitor.AlbionGameProcessName + ".exe",
            Environment.MachineName, scenario, phase, output);
        return (report, output);
    }

    // ETW frame events need an administrator token. The Client itself stays
    // unprivileged; only the bundled collector is elevated, once per capture.
    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static async Task RunAttachedAsync(string executable, string[] arguments, string session, string csv,
        CancellationToken cancellation)
    {
        using var sessionLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        sessionLimit.CancelAfter(TimeSpan.FromSeconds(85));
        using var collector = Start(executable, arguments);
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
    }

    private static async Task RunElevatedAsync(string executable, string[] arguments, string csv,
        CancellationToken cancellation)
    {
        Process collector;
        try
        {
            collector = Process.Start(new ProcessStartInfo(executable, WindowsCommandLine.Quote(arguments))
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(executable)!
            }) ?? throw new InvalidOperationException("Falha ao abrir o coletor.");
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            throw new InvalidOperationException(
                "A medição precisa da permissão do Windows para ler os quadros do jogo. Clique em Sim na próxima vez.");
        }

        using (collector)
        {
            // An unelevated process cannot stop the elevated collector. It ends by
            // itself after the timed capture or when Albion closes; a cancelled
            // round is simply discarded.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(TimeSpan.FromSeconds(85));
            try
            {
                await collector.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryDelete(csv);
                cancellation.ThrowIfCancellationRequested();
                throw new TimeoutException("A captura superou o tempo limite. O coletor encerra sozinho em seguida.");
            }
            if (collector.ExitCode != 0 || !File.Exists(csv))
                throw new InvalidOperationException($"PresentMon não concluiu a sessão ETW (código {collector.ExitCode}).");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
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
