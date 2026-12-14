using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows;
using StatisticsAnalysisTool.Imortais.Performance;

namespace StatisticsAnalysisTool.UserControls;

public partial class PerformanceControl
{
    private sealed record MonitorChoice(string DeviceName, string Label);

    private static readonly TimeSpan TrialDuration = TimeSpan.FromSeconds(15);
    private readonly NvidiaResolutionTrial _trial = new();
    private readonly AlbionWindowProfile _windowProfile = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _clock = new();
    private bool _saved;
    private ApoReport _before;
    private ApoReport _after;

    public PerformanceControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RefreshMonitors();
            DescribeTarget();
        };
        _timer.Tick += (_, _) => UpdateCountdown();
    }

    internal void RestoreOnClose()
    {
        _windowProfile.RestoreOnClose();
        _capture?.Cancel();
        _timer.Stop();
        try
        {
            _trial.Restore();
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVIDIA display trial cleanup failed");
        }
        try
        {
            _trial.Dispose();
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVAPI could not be unloaded");
        }
    }

    private void RefreshMonitors()
    {
        if (_trial.IsPending)
            return;

        var selectedName = (Monitors.SelectedItem as MonitorChoice)?.DeviceName;
        var available = System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(screen => screen.Primary)
            .Select(screen => new MonitorChoice(screen.DeviceName,
                screen.DeviceName + (screen.Primary ? " (principal)" : string.Empty))).ToArray();
        Monitors.ItemsSource = available;
        Monitors.SelectedItem = available.FirstOrDefault(monitor => monitor.DeviceName == selectedName)
                                ?? available.FirstOrDefault();
    }

    private PixelSize? FixedSize => SizeChoice.SelectedIndex == 1 ? AlbionWindowGeometry.Classic : null;

    private PixelSize? TargetFor(MonitorChoice monitor) =>
        WindowsDisplayModes.TryReadDesktop(monitor.DeviceName, out var desktop)
            ? AlbionWindowGeometry.DisplayModeSize(desktop.Width, desktop.Height, FixedSize)
            : null;

    private void SizeChoice_SelectionChanged(object sender, SelectionChangedEventArgs e) => DescribeTarget();
    private void Monitors_SelectionChanged(object sender, SelectionChangedEventArgs e) => DescribeTarget();

    private void DescribeTarget()
    {
        if (!IsLoaded || _trial.IsPending || Monitors.SelectedItem is not MonitorChoice monitor)
            return;
        WindowStatus.Text = TargetFor(monitor) is { } size
            ? $"Modo a cadastrar nesse monitor: {AlbionWindowGeometry.Label(size)}."
            : "Esse monitor não comporta o tamanho escolhido.";
    }

    private async void ApplyWindow_Click(object sender, RoutedEventArgs e)
    {
        var fixedSize = FixedSize;
        await RunWindowActionAsync(() => _windowProfile.ApplyAsync(fixedSize));
    }

    private async void RestoreWindow_Click(object sender, RoutedEventArgs e) =>
        await RunWindowActionAsync(_windowProfile.RestoreAsync);

    private async Task RunWindowActionAsync(Func<Task<string>> action)
    {
        WindowActions.IsEnabled = false;
        WindowModeStatus.Text = "Verificando a janela do Albion…";
        try
        {
            WindowModeStatus.Text = await action();
        }
        finally
        {
            WindowActions.IsEnabled = true;
        }
    }

    private void CheckMode_Click(object sender, RoutedEventArgs e)
    {
        RefreshMonitors();
        if (Monitors.SelectedItem is MonitorChoice monitor)
            ShowAvailability(monitor);
        else
            WindowStatus.Text = "Nenhum monitor ativo foi encontrado.";
    }

    private void TestMode_Click(object sender, RoutedEventArgs e)
    {
        if (_capture is not null || _scanning || Monitors.SelectedItem is not MonitorChoice monitor)
            return;
        if (TargetFor(monitor) is not { } target)
        {
            WindowStatus.Text = "Esse monitor não comporta o tamanho escolhido.";
            return;
        }
        if (WindowsDisplayModes.IsListed(monitor.DeviceName, target))
        {
            ShowAvailability(monitor);
            return;
        }

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"O driver NVIDIA vai testar {AlbionWindowGeometry.Label(target)} nesse monitor. A imagem pode piscar. " +
            "Se você não salvar em até 15 segundos, o Client pedirá a restauração do modo anterior. Iniciar?",
            "Testar resolução no monitor", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _saved = false;
            _trial.Start(monitor.DeviceName, target);
            _clock.Restart();
            UpdateTrialControls();
            UpdateCountdown();
            _timer.Start();
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVIDIA custom display trial could not start");
            CompleteTrial("O teste falhou. " + error.Message);
        }
    }

    private void SaveMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_trial.IsPending || !_clock.IsRunning || _clock.Elapsed >= TrialDuration)
        {
            CompleteTrial("O tempo do teste acabou.");
            return;
        }

        _timer.Stop();
        try
        {
            _trial.Save();
            _saved = true;
            CompleteTrial("Modo salvo no driver NVIDIA.");
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVIDIA custom display could not be saved");
            CompleteTrial("O driver não confirmou o salvamento. " + error.Message);
        }
    }

    private void CancelMode_Click(object sender, RoutedEventArgs e) =>
        CompleteTrial(_saved ? "Modo salvo no driver NVIDIA." : "Teste cancelado.");

    private void UpdateCountdown()
    {
        var seconds = (int)Math.Ceiling((TrialDuration - _clock.Elapsed).TotalSeconds);
        if (seconds <= 0)
        {
            CompleteTrial("O tempo do teste acabou.");
            return;
        }
        SaveMode.IsEnabled = _trial.IsVisible;
        WindowStatus.Text = SaveMode.IsEnabled
            ? $"Prévia em andamento. Salve em até {seconds} s ou aguarde a restauração."
            : $"Aguardando o Windows confirmar a prévia. Restam {seconds} s.";
    }

    private void CompleteTrial(string message)
    {
        _timer.Stop();
        _clock.Reset();
        try
        {
            if (!_trial.Restore())
                message += " A restauração ainda não foi confirmada. Clique em Cancelar e restaurar.";
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVIDIA display could not be restored");
            message += " A restauração falhou. Volte à resolução anterior pelo Windows.";
        }

        UpdateTrialControls();
        if (_saved && !_trial.IsPending && Monitors.SelectedItem is MonitorChoice monitor)
            ShowAvailability(monitor);
        else
            WindowStatus.Text = message;
    }

    private void UpdateTrialControls()
    {
        CheckMode.IsEnabled = Monitors.IsEnabled = SizeChoice.IsEnabled = !_trial.IsPending;
        TestMode.IsEnabled = !_trial.IsPending && _capture is null && !_scanning;
        UpdateApoControls();
        TrialActions.Visibility = _trial.IsPending ? Visibility.Visible : Visibility.Collapsed;
        SaveMode.IsEnabled = false;
    }

    private void ShowAvailability(MonitorChoice monitor)
    {
        if (TargetFor(monitor) is not { } size)
        {
            WindowStatus.Text = "Esse monitor não comporta o tamanho escolhido.";
            return;
        }
        var label = AlbionWindowGeometry.Label(size);
        WindowStatus.Text = WindowsDisplayModes.IsListed(monitor.DeviceName, size)
            ? $"O Windows lista {label}. Reabra o Albion e confira em Configurações → Gráficos → Resolução."
            : $"O Windows ainda não lista {label} nesse monitor. Confira a lista no aplicativo NVIDIA.";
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
            SetReport(phase, report, dialog.FileName);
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
