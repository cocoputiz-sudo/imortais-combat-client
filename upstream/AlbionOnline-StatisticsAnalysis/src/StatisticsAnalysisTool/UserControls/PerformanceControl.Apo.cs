using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using StatisticsAnalysisTool.Imortais.Performance;

namespace StatisticsAnalysisTool.UserControls;

public partial class PerformanceControl
{
    private sealed record Profile(string Setting, string Original, string Candidate);

    private CancellationTokenSource _capture;
    private bool _scanning;

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_capture is not null || _scanning || _trial.IsPending)
            return;
        _scanning = true;
        UpdateTrialControls();
        ApoStatus.Text = "Lendo hardware e drivers…";
        try
        {
            var result = await Task.Run(ApoHardware.ScanAsync);
            ApoStatus.Text = result.Summary + "\n" + Path.GetFileName(result.Path);
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "APO hardware inventory failed");
            ApoStatus.Text = "Falha no diagnóstico. " + error.Message;
        }
        finally
        {
            _scanning = false;
            UpdateTrialControls();
        }
    }

    private async void RecordBefore_Click(object sender, RoutedEventArgs e) => await RecordAsync("antes");
    private async void RecordAfter_Click(object sender, RoutedEventArgs e) => await RecordAsync("depois");
    private void CancelCapture_Click(object sender, RoutedEventArgs e) => _capture?.Cancel();

    private async Task RecordAsync(string phase)
    {
        if (_capture is not null || _scanning || _trial.IsPending)
            return;
        var scenario = Scenario.Text.Trim();
        if (scenario.Length == 0)
        {
            ApoStatus.Text = "Dê um nome ao cenário, como cidade ou ZvZ.";
            return;
        }
        if (phase == "depois" && (_before is null || _before.Scenario != scenario ||
                                  _before.Machine != Environment.MachineName ||
                                  _before.Source != "PresentMon/MsBetweenPresents"))
        {
            ApoStatus.Text = "Grave ou importe uma rodada antes para esta máquina e cenário.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _capture = cancellation;
        UpdateTrialControls();
        ApoStatus.Text = "Volte ao Albion em até 5 segundos e jogue normalmente por 60 segundos.";
        try
        {
            var capture = await ApoCapture.RecordAsync(scenario, phase, cancellation.Token);
            if (phase == "antes")
            {
                _after = null;
                AfterStatus.Text = "Depois · aguardando medição";
            }
            SetReport(phase, capture.Report, capture.Path);
            ApoStatus.Text = "Captura concluída. O CSV e o relatório foram salvos localmente.";
        }
        catch (OperationCanceledException)
        {
            ApoStatus.Text = "Captura cancelada.";
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "APO frame capture failed");
            ApoStatus.Text = "Falha na captura. " + error.Message;
        }
        finally
        {
            _capture = null;
            UpdateTrialControls();
        }
    }

    private void UpdateApoControls()
    {
        BenchmarkActions.IsEnabled = _capture is null && !_scanning && !_trial.IsPending;
        CancelCapture.IsEnabled = _capture is not null;
    }

    private void SetReport(string phase, ApoReport report, string path)
    {
        if (phase == "antes")
        {
            _before = report;
            BeforeStatus.Text = "Antes · " + Path.GetFileName(path);
        }
        else
        {
            _after = report;
            AfterStatus.Text = "Depois · " + Path.GetFileName(path);
        }
        UpdateReport();
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        var profile = new Profile(ProfileSetting.Text.Trim(), ProfileOriginal.Text.Trim(), ProfileCandidate.Text.Trim());
        if (string.IsNullOrEmpty(profile.Setting) || string.IsNullOrEmpty(profile.Original) ||
            string.IsNullOrEmpty(profile.Candidate) || string.Equals(profile.Original, profile.Candidate, StringComparison.OrdinalIgnoreCase))
        {
            ProfileStatus.Text = "Informe o ajuste e dois valores diferentes.";
            return;
        }
        try
        {
            using var file = File.Open(ApoCapture.NewFile("perfil", "json"), FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(file, profile);
            ProfileStatus.Text = $"Backup salvo. No menu do Albion, teste {profile.Setting} em {profile.Candidate}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ProfileStatus.Text = "Falha ao salvar perfil. " + error.Message;
        }
    }

    private void RestoreProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ApoCapture.DirectoryPath);
            var latest = new DirectoryInfo(ApoCapture.DirectoryPath).EnumerateFiles("perfil-*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
            if (latest is null)
            {
                ProfileStatus.Text = "Ainda não há um perfil salvo neste computador.";
                return;
            }
            using var file = latest.OpenRead();
            var profile = JsonSerializer.Deserialize<Profile>(file) ?? throw new InvalidDataException("Perfil vazio.");
            ProfileStatus.Text = $"No menu do Albion, restaure {profile.Setting} para {profile.Original}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            ProfileStatus.Text = "Falha ao ler perfil. " + error.Message;
        }
    }

    private void OpenApoFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ApoCapture.DirectoryPath);
            using var process = Process.Start(new ProcessStartInfo(ApoCapture.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ApoStatus.Text = "Falha ao abrir a pasta. " + error.Message;
        }
    }
}
