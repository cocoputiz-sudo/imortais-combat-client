using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using StatisticsAnalysisTool.Imortais.Performance;

namespace StatisticsAnalysisTool.UserControls;

public partial class PerformanceControl
{
    private readonly AlbionWindowProfile _profile = new();
    private ApoReport _before;
    private ApoReport _after;

    public PerformanceControl() => InitializeComponent();

    internal void RestoreOnClose() => _profile.RestoreOnClose();

    private async void Apply_Click(object sender, RoutedEventArgs e) =>
        await RunWindowActionAsync(_profile.ApplyAsync);

    private async void Restore_Click(object sender, RoutedEventArgs e) =>
        await RunWindowActionAsync(_profile.RestoreAsync);

    private async Task RunWindowActionAsync(Func<Task<string>> action)
    {
        WindowActions.IsEnabled = false;
        WindowStatus.Text = "Verificando a janela do Albion…";
        try
        {
            WindowStatus.Text = await action();
        }
        finally
        {
            WindowActions.IsEnabled = true;
        }
    }

    private void Before_Click(object sender, RoutedEventArgs e) => Import("antes");
    private void After_Click(object sender, RoutedEventArgs e) => Import("depois");

    private void Import(string phase)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar rodada " + phase,
            Filter = "Relatório APO (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        try
        {
            using var file = File.OpenRead(dialog.FileName);
            var report = ApoReport.Read(file);
            if (report.Phase != phase)
                throw new InvalidDataException("O relatório não corresponde à fase " + phase + ".");
            if (phase == "antes")
            {
                _before = report;
                BeforeStatus.Text = "Antes · " + Path.GetFileName(dialog.FileName);
            }
            else
            {
                _after = report;
                AfterStatus.Text = "Depois · " + Path.GetFileName(dialog.FileName);
            }
            UpdateReport();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            ReportStatus.Text = "Falha ao importar. " + error.Message;
        }
    }

    private void UpdateReport()
    {
        var report = _before ?? _after;
        var header = $"{report.Machine} · {report.Scenario}\n{report.Source} · {report.Quality}";
        if (_before is null || _after is null)
        {
            ReportStatus.Text = $"{header}\nFPS médio {report.Fps:F1} · 1% low {report.Low:F1} FPS · " +
                $"p99 {report.P99:F2} ms · picos > 50 ms {report.Peaks:F1}/min";
            return;
        }

        var error = _before.Incompatibility(_after);
        ReportStatus.Text = error ?? $"{header}\n" +
            $"FPS médio   {_before.Fps:F1} → {_after.Fps:F1}\n" +
            $"1% low   {_before.Low:F1} → {_after.Low:F1} FPS\n" +
            $"p99   {_before.P99:F2} → {_after.P99:F2} ms\n" +
            $"Picos > 50 ms   {_before.Peaks:F1} → {_after.Peaks:F1}/min";
    }
}
