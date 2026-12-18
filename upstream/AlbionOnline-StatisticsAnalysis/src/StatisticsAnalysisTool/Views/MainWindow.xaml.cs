using Serilog;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.Network.PacketProviders;
using StatisticsAnalysisTool.ViewModels;
using StatisticsAnalysisTool.Imortais;
using StatisticsAnalysisTool.Imortais.Highlights;
using StatisticsAnalysisTool.Imortais.DeathReview;
using StatisticsAnalysisTool.Updater;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace StatisticsAnalysisTool.Views;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow
{
    private readonly MainWindowViewModel _mainWindowViewModel;
    private readonly WindowChromeController _windowChromeController;
    private readonly DispatcherTimer _applicationUptimeTimer;
    private readonly DispatcherTimer _imortaisStatusTimer;
    private readonly SystemTrayService _systemTrayService;
    private readonly AlbionGameProcessMonitor _albionGameProcessMonitor;
    private readonly HighlightRecorderService _highlightRecorder;
    private bool _imortaisPilotSplashClosed;
    private bool _imortaisPilotNoticeQueued;
    private bool _imortaisPilotNoticeShowing;

    public MainWindow(MainWindowViewModel mainWindowViewModel)
    {
        InitializeComponent();
        InitGuildServerSelector();
        _applicationUptimeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _applicationUptimeTimer.Tick += ApplicationUptimeTimer_OnTick;
        _imortaisStatusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _imortaisStatusTimer.Tick += ImortaisStatusTimer_OnTick;
        _windowChromeController = new WindowChromeController(
            this,
            MaximizedButton,
            ResizeMode.CanResizeWithGrip,
            ResizeMode.NoResize);
        InitWindow();
        _systemTrayService = new SystemTrayService(this, mainWindowViewModel);
        _albionGameProcessMonitor = new AlbionGameProcessMonitor();
        ServiceLocator.Register<AlbionGameProcessMonitor>(_albionGameProcessMonitor);
        _albionGameProcessMonitor.GameStarted += AlbionGameProcessMonitor_OnGameStarted;
        _albionGameProcessMonitor.GameStopped += AlbionGameProcessMonitor_OnGameStopped;
        _highlightRecorder = new HighlightRecorderService();
        _highlightRecorder.StatusChanged += HighlightRecorder_OnStatusChanged;
        _mainWindowViewModel = mainWindowViewModel;
        DataContext = _mainWindowViewModel;
        Loaded += MainWindow_OnLoaded;
        UpdateApplicationUptime();
        ImortaisEventBridge.Start();
        UpdateImortaisStatus();
        UpdateEconomyPilotUi();
        UpdateImortaisBackgroundRecordingUi();
        UpdateImortaisGuildDumpUi();
        UpdateImortaisDeathReviewUi();
        UpdateImortaisVpnUi();
        if (ImortaisBuildIdentityLabel != null) ImortaisBuildIdentityLabel.Text = "BUILD: " + ImortaisBuildIdentity.Display;
        _applicationUptimeTimer.Start();
        _imortaisStatusTimer.Start();
    }

    public void InitWindow()
    {
        Height = SettingsController.CurrentSettings.MainWindowHeight;
        Width = SettingsController.CurrentSettings.MainWindowWidth;
        Left = SettingsController.CurrentSettings.MainWindowLeftPosition;
        Top = SettingsController.CurrentSettings.MainWindowTopPosition;
        if (SettingsController.CurrentSettings.MainWindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        if (SettingsController.CurrentSettings.MainWindowLeftPosition == 0 && SettingsController.CurrentSettings.MainWindowLeftPosition == 0)
        {
            Utilities.CenterWindowOnScreen(this);
        }
    }

    private void Hotbar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _windowChromeController.DragMoveOnMouseDown(e);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Application.Current?.Shutdown();
    }

    private void MainWindow_OnClosing(object sender, EventArgs eventArgs)
    {
        ImortaisPerformancePanel.RestoreOnClose();
        var windowStateForPersistence = _systemTrayService.WindowStateForPersistence;
        Loaded -= MainWindow_OnLoaded;
        IsVisibleChanged -= ImortaisPilotWindow_OnIsVisibleChanged;
        StateChanged -= ImortaisPilotWindow_OnStateChanged;
        _applicationUptimeTimer.Stop();
        _imortaisStatusTimer.Stop();
        _albionGameProcessMonitor.GameStarted -= AlbionGameProcessMonitor_OnGameStarted;
        _albionGameProcessMonitor.GameStopped -= AlbionGameProcessMonitor_OnGameStopped;
        _highlightRecorder.StatusChanged -= HighlightRecorder_OnStatusChanged;
        _highlightRecorder.Dispose();
        _albionGameProcessMonitor.Dispose();
        _systemTrayService.Dispose();
        _mainWindowViewModel.DisposeItemDetails();
        _mainWindowViewModel.CraftingBindings.DisposeLossExplorer();
        SettingsController.SetWindowSettings(windowStateForPersistence, Height, Width, Left, Top);
    }

    private void MainWindow_OnLoaded(object sender, RoutedEventArgs eventArgs)
    {
        Loaded -= MainWindow_OnLoaded;

        var settings = SettingsController.CurrentSettings;
        ImortaisHighlightFpsCombo.SelectedIndex = NormalizeHighlightFps(settings.ImortaisHighlightFps) == 30 ? 0 : 1;
        UpdateImortaisTopDpsUi();
        _albionGameProcessMonitor.SetMonitoringEnabled(AlbionGameProcessMonitor.IsMonitoringRequired(settings));
        if (settings.IsImortaisBackgroundRecordingEnabled)
        {
            _highlightRecorder.Enable(
                NormalizeHighlightFps(settings.ImortaisHighlightFps),
                settings.IsImortaisAutoSaveAbatesEnabled,
                settings.IsImortaisAutoSaveDeathsEnabled,
                settings.IsImortaisAutoSaveMassAbatesEnabled);
        }
        UpdateImortaisBackgroundRecordingUi();

        var shouldRemainVisibleForRunningGame = settings.IsOpenWithGameActive
                                                && _albionGameProcessMonitor.IsGameRunning;
        if (settings.IsStartInSystemTrayActive && !shouldRemainVisibleForRunningGame)
        {
            _systemTrayService.HideWindowInSystemTray(false);
        }
    }

    private async void AlbionGameProcessMonitor_OnGameStarted(object sender, EventArgs eventArgs)
    {
        var settings = SettingsController.CurrentSettings;
        if (settings.IsImortaisBackgroundRecordingEnabled)
        {
            _highlightRecorder.OnAlbionStarted(
                NormalizeHighlightFps(settings.ImortaisHighlightFps),
                settings.IsImortaisAutoSaveAbatesEnabled,
                settings.IsImortaisAutoSaveDeathsEnabled,
                settings.IsImortaisAutoSaveMassAbatesEnabled);
        }
        if (settings.IsOpenWithGameActive)
        {
            _systemTrayService.RestoreWindowFromSystemTray();
        }

        if (!settings.IsStartTrackingWithGameActive
            || _mainWindowViewModel.IsTrackingActive
            || !ServiceLocator.IsServiceInDictionary<TrackingController>())
        {
            return;
        }

        try
        {
            await ServiceLocator.Resolve<TrackingController>().StartTrackingAsync();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Tracking could not be started when Albion Online started");
        }
    }

    private void AlbionGameProcessMonitor_OnGameStopped(object sender, EventArgs eventArgs)
    {
        var settings = SettingsController.CurrentSettings;
        if (settings.IsImortaisBackgroundRecordingEnabled)
        {
            _highlightRecorder.OnAlbionStopped();
        }
        if (settings.IsStopTrackingWithGameActive
            && _mainWindowViewModel.IsTrackingActive
            && ServiceLocator.IsServiceInDictionary<TrackingController>())
        {
            try
            {
                ServiceLocator.Resolve<TrackingController>().StopTracking();
            }
            catch (Exception exception)
            {
                Log.Error(exception, "Tracking could not be stopped when Albion Online closed");
            }
        }

        if (settings.IsHideWithGameActive)
        {
            _systemTrayService.HideWindowInSystemTray(false);
        }
    }

    private void ApplicationUptimeTimer_OnTick(object sender, EventArgs e)
    {
        UpdateApplicationUptime();
    }

    private void UpdateApplicationUptime()
    {
        ApplicationUptimeLabel.Content = App.ApplicationUptime.ToTimerString();
    }

    private void ImortaisStatusTimer_OnTick(object sender, EventArgs e)
    {
        var settings=SettingsController.CurrentSettings;
        if(settings.IsImortaisBackgroundRecordingEnabled)
        {
            _highlightRecorder.Tick(NormalizeHighlightFps(settings.ImortaisHighlightFps));
        }
        UpdateImortaisStatus();
        UpdateEconomyPilotUi();
        UpdateImortaisBackgroundRecordingUi();
        UpdateImortaisVpnUi();
    }

    // Guildas cadastradas no seletor; o texto também aceita o endereço https do War Room.
    private void InitGuildServerSelector()
    {
        if (GuildServerComboBox == null) return;
        GuildServerComboBox.Items.Clear();
        foreach (var server in GuildIdentity.KnownServers)
            GuildServerComboBox.Items.Add(server.Name);
        GuildServerComboBox.Text = GuildIdentity.LabelForServer(ImortaisEventBridge.CurrentServerUrl);
    }

    private void UpdateImortaisStatus()
    {
        if (GuildHomeGuildNameText != null)
            GuildHomeGuildNameText.Text = ImortaisEventBridge.CurrentGuildName;
        if (_mainWindowViewModel == null) return;

        var status = ImortaisEventBridge.GetStatus();

        if (!status.Enabled)
        {
            SetImortaisStatus(ImortaisHomeWarRoomStatusText, "● DESATIVADO", Brushes.Gray);
            SetImortaisStatus(ImortaisHomeTelemetryStatusText, "● DESATIVADA", Brushes.Gray);
        }
        else if (!status.Configured)
        {
            SetImortaisStatus(ImortaisHomeWarRoomStatusText, "● NÃO CONFIGURADO", Brushes.IndianRed);
            SetImortaisStatus(ImortaisHomeTelemetryStatusText, "● SEM CHAVE", Brushes.IndianRed);
        }
        else if (status.WarRoomConnected)
        {
            SetImortaisStatus(ImortaisHomeWarRoomStatusText, "● CONECTADO", Brushes.LimeGreen);
            var recent = status.LastSuccessfulContactUtc.HasValue
                         && DateTime.UtcNow - status.LastSuccessfulContactUtc.Value < TimeSpan.FromSeconds(15);
            SetImortaisStatus(
                ImortaisHomeTelemetryStatusText,
                recent ? "● ENVIANDO / SINCRONIZADA" : "● CONECTADA",
                recent ? Brushes.LimeGreen : Brushes.Gold);
        }
        else
        {
            SetImortaisStatus(ImortaisHomeWarRoomStatusText, "● RECONECTANDO...", Brushes.Gold);
            var detail = string.IsNullOrWhiteSpace(status.LastError) ? "AGUARDANDO SERVIDOR" : status.LastError;
            if (detail.Length > 42) detail = detail[..42] + "...";
            SetImortaisStatus(ImortaisHomeTelemetryStatusText, "● " + detail.ToUpperInvariant(), Brushes.Gold);
        }

        var gameDetected = _mainWindowViewModel.MainStatusBindings?.IsGameDataDetected == true;
        ImortaisEventBridge.SetGameDetected(gameDetected);
        SetImortaisStatus(
            ImortaisHomeAlbionStatusText,
            gameDetected ? "● CAPTURANDO" : "● AGUARDANDO DADOS...",
            gameDetected ? Brushes.LimeGreen : Brushes.Gold);

        var ctaText = !string.IsNullOrWhiteSpace(status.CtaTime)
            ? $"{status.CtaTime} · VINCULADO"
            : !string.IsNullOrWhiteSpace(status.CtaEventId)
                ? $"#{status.CtaEventId} · VINCULADO"
                : "NENHUM CTA ATIVO";
        SetImortaisStatus(
            ImortaisHomeCtaStatusText,
            ctaText,
            !string.IsNullOrWhiteSpace(status.CtaEventId) ? Brushes.LimeGreen : Brushes.LightSlateGray);

        var partyCount = Math.Max(0, _mainWindowViewModel.PartyMemberNumber);
        SetImortaisStatus(
            ImortaisHomePartyStatusText,
            $"{partyCount} detectado{(partyCount == 1 ? string.Empty : "s")}",
            partyCount > 0 ? Brushes.LightGreen : Brushes.LightSlateGray);

        if(ImortaisPairingStatusText!=null&&ImortaisPairingButton?.IsEnabled==true)
        {
            var credential=ImortaisCredentialPresentation.Describe(
                status.Enabled,status.Configured,status.CredentialMode,status.RankingEligible);
            ImortaisPairingStatusText.Text=credential.Text;
            ImortaisPairingStatusText.Foreground=credential.Healthy
                ?Brushes.LimeGreen
                :status.CredentialMode=="none"?Brushes.IndianRed:Brushes.Gold;
        }
        ImortaisEventBridge.SetGameGuild(_mainWindowViewModel.UserTrackingBindings?.GuildName);
        if (ImortaisGuildLinkText != null)
        {
            var link = ImortaisEventBridge.CurrentGuildLink;
            ImortaisGuildLinkText.Text = status.Configured ? link.Text : "PAREIE O CLIENT PARA CONFIRMAR A GUILDA";
            ImortaisGuildLinkText.Foreground = !status.Configured ? Brushes.LightSlateGray : link.State switch
            {
                GuildLinkState.Match => Brushes.LimeGreen,
                GuildLinkState.Mismatch => Brushes.IndianRed,
                _ => Brushes.LightSlateGray
            };
        }
        if (ImortaisPairingsText != null)
        {
            var paired = ImortaisEventBridge.PairedGuildLabels;
            ImortaisPairingsText.Text = paired.Count == 0
                ? string.Empty
                : "PAREADO COM: " + string.Join(", ", paired.Select(x => x.ToUpperInvariant()))
                  + (paired.Count > 1 ? " · O ENVIO SEGUE A GUILDA DO PERSONAGEM LOGADO" : " · PARA OUTRA GUILDA, ESCOLHA E ATIVE COM O CÓDIGO DELA");
        }
        UpdateImortaisDiagnostics(status);
    }

    private void UpdateImortaisDiagnostics(ImortaisEventBridge.BridgeStatus status)
    {
        if (ImortaisDiagnosticsVersionText == null) return;

        ImortaisDiagnosticsVersionText.Text = $"v{GetCombatClientVersion()}";

        var updaterStatus = AutoUpdateController.LastUpdateCheckStatus;
        ImortaisDiagnosticsUpdaterText.Text = updaterStatus;
        ImortaisDiagnosticsUpdaterText.Foreground = updaterStatus switch
        {
            "ATUALIZADO" => Brushes.LimeGreen,
            "ATUALIZAÇÃO DISPONÍVEL" => Brushes.Gold,
            "FALHA NA VERIFICAÇÃO" => Brushes.IndianRed,
            "VERIFICANDO..." => Brushes.DeepSkyBlue,
            _ => Brushes.LightSlateGray
        };

        ImortaisDiagnosticsLastCheckText.Text = AutoUpdateController.LastUpdateCheckUtc.HasValue
            ? AutoUpdateController.LastUpdateCheckUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss")
            : "ainda não realizada";

        ImortaisDiagnosticsLastContactText.Text = status.LastSuccessfulContactUtc.HasValue
            ? $"{FormatRelativeTime(status.LastSuccessfulContactUtc.Value)} · {status.LastSuccessfulContactUtc.Value.ToLocalTime():HH:mm:ss}"
            : "aguardando primeiro contato";

        ImortaisDiagnosticsOutboxText.Text =
            $"{status.PendingEvents} evento{(status.PendingEvents == 1 ? string.Empty : "s")} · {FormatByteCount(status.PendingBytes)}";

        ImortaisDiagnosticsHeartbeatText.Text = status.LastHeartbeatEnqueuedUtc.HasValue
            ? $"{FormatRelativeTime(status.LastHeartbeatEnqueuedUtc.Value)} · {status.LastHeartbeatEnqueuedUtc.Value.ToLocalTime():HH:mm:ss}"
            : "aguardando primeiro heartbeat";
        ImortaisDiagnosticsHeartbeatText.Foreground = status.LastHeartbeatEnqueuedUtc.HasValue
            && DateTime.UtcNow - status.LastHeartbeatEnqueuedUtc.Value <= TimeSpan.FromSeconds(30)
                ? Brushes.LimeGreen
                : Brushes.Gold;

        ImortaisDiagnosticsPartyText.Text = status.LastPartySnapshotAtUtc.HasValue
            ? $"{status.LastPartyMemberCount} membro{(status.LastPartyMemberCount == 1 ? string.Empty : "s")} · {FormatRelativeTime(status.LastPartySnapshotAtUtc.Value)} · {status.PartySnapshotDeduplicatedCount} repetido{(status.PartySnapshotDeduplicatedCount == 1 ? string.Empty : "s")} ignorado{(status.PartySnapshotDeduplicatedCount == 1 ? string.Empty : "s")}"
            : $"nenhum snapshot · {status.PartySnapshotDeduplicatedCount} repetido{(status.PartySnapshotDeduplicatedCount == 1 ? string.Empty : "s")} ignorado{(status.PartySnapshotDeduplicatedCount == 1 ? string.Empty : "s")}";

        if (ImortaisDiagnosticsMightText != null)
            ImortaisDiagnosticsMightText.Text =
                $"Might + Challenge + Temporada: enviados {status.GuildMightSentAttempts} · aceitos {status.GuildMightServerAccepted} · erros/retentativas {status.GuildMightRejectedAttempts} · pendentes {status.GuildMightPending} · chavinhas {status.GuildChallengeProbeCount} · temporada {status.GuildSeasonProbeCount}";

        ImortaisDiagnosticsGuildText.Text = status.LastGuildPresenceProbeAtUtc.HasValue
            ? $"{status.GuildPresenceDistinctPlayers} jogador{(status.GuildPresenceDistinctPlayers == 1 ? string.Empty : "es")} distintos · {status.GuildPresenceProbeCount} eventos · último {FormatRelativeTime(status.LastGuildPresenceProbeAtUtc.Value)}"
            : "aguardando Guild Presence";

        ImortaisDiagnosticsGameText.Text = status.GameDetected switch
        {
            true => "SIM · dados do Albion detectados",
            false => "NÃO · aguardando dados do Albion",
            _ => "aguardando detecção"
        };
        ImortaisDiagnosticsGameText.Foreground = status.GameDetected == true ? Brushes.LimeGreen : Brushes.Gold;

        ImortaisDiagnosticsActivityText.Text = status.RecentActivity.Count > 0
            ? string.Join(Environment.NewLine, status.RecentActivity.Reverse())
            : "Nenhuma atividade registrada nesta sessão.";

        ImortaisDiagnosticsErrorText.Text = string.IsNullOrWhiteSpace(status.LastError)
            ? "nenhum"
            : status.LastError;
    }

    private static int NormalizeHighlightFps(int fps) => fps == 30 ? 30 : 60;

    private void HighlightRecorder_OnStatusChanged(object sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(UpdateImortaisBackgroundRecordingUi);
            return;
        }
        UpdateImortaisBackgroundRecordingUi();
    }

    private void UpdateImortaisBackgroundRecordingUi()
    {
        if (ImortaisBackgroundRecordingButton == null) return;

        var requested = SettingsController.CurrentSettings.IsImortaisBackgroundRecordingEnabled;
        var status = _highlightRecorder.Snapshot();

        if (!requested || status.State == HighlightRecorderService.RecorderState.Disabled)
        {
            ImortaisBackgroundRecordingButton.Content = "GRAVAÇÃO: NÃO";
            ImortaisBackgroundRecordingButton.Foreground = Brushes.IndianRed;
        }
        else if (status.State == HighlightRecorderService.RecorderState.Unavailable)
        {
            ImortaisBackgroundRecordingButton.Content = "HIGHLIGHTS INDISPONÍVEIS";
            ImortaisBackgroundRecordingButton.Foreground = Brushes.IndianRed;
        }
        else
        {
            ImortaisBackgroundRecordingButton.Content = status.State switch
            {
                HighlightRecorderService.RecorderState.Running => "GRAVAÇÃO: SIM",
                HighlightRecorderService.RecorderState.Starting => "GRAVAÇÃO: INICIANDO",
                _ => "GRAVAÇÃO: SIM · AGUARDANDO"
            };
            ImortaisBackgroundRecordingButton.Foreground =
                status.State == HighlightRecorderService.RecorderState.Running ? Brushes.LimeGreen : Brushes.Gold;
        }

        ImortaisBackgroundRecordingButton.ToolTip = status.Message ??
            (requested ? "Replay buffer habilitado." : "Nenhuma captura ou encoder de highlights está ativo.");

        if(ImortaisAutoSaveAbatesCheckBox!=null)
        {
            ImortaisAutoSaveAbatesCheckBox.IsChecked=SettingsController.CurrentSettings.IsImortaisAutoSaveAbatesEnabled;
            ImortaisAutoSaveAbatesCheckBox.IsEnabled=requested;
        }
        if(ImortaisAutoSaveDeathsCheckBox!=null)
        {
            ImortaisAutoSaveDeathsCheckBox.IsChecked=SettingsController.CurrentSettings.IsImortaisAutoSaveDeathsEnabled;
            ImortaisAutoSaveDeathsCheckBox.IsEnabled=requested;
        }

        if(ImortaisAutoSaveMassAbatesCheckBox!=null)
        {
            ImortaisAutoSaveMassAbatesCheckBox.IsChecked=SettingsController.CurrentSettings.IsImortaisAutoSaveMassAbatesEnabled;
            ImortaisAutoSaveMassAbatesCheckBox.IsEnabled=requested;
        }
        if (ImortaisHighlightStatusText != null)
        {
            var border = status.State == HighlightRecorderService.RecorderState.Running
                ? status.BorderlessRequestAccepted
                    ? " · pedido sem borda aceito pela API (confirme visualmente)"
                    : " · a borda de captura pode permanecer"
                : string.Empty;
            var frameError = status.State == HighlightRecorderService.RecorderState.Running
                             && !string.IsNullOrWhiteSpace(status.LastCaptureError)
                ? $" · ERRO [{status.LastCaptureErrorStage ?? "FRAME"}]: {status.LastCaptureError}"
                : string.Empty;
            var audio = status.State == HighlightRecorderService.RecorderState.Running
                ? $" · {status.AudioStatus}" +
                  (string.IsNullOrWhiteSpace(status.AudioError) ? string.Empty : $" (erro: {status.AudioError})")
                : string.Empty;
            var recentlySaved=status.LastAutoSavedUtc.HasValue
                && DateTime.UtcNow-status.LastAutoSavedUtc.Value<TimeSpan.FromSeconds(10);
            var savedNotice=recentlySaved
                ? $" · Highlight salvo · {Path.GetFileName(status.LastAutoSavedPath)}"
                : string.Empty;
            var autoError=string.IsNullOrWhiteSpace(status.LastAutoSaveError)
                ? string.Empty
                : $" · auto-highlight: {status.LastAutoSaveError}";
            ImortaisHighlightStatusText.Text = (status.Message ?? "Gravação em segundo plano desligada.") + savedNotice + border + audio + frameError + autoError;
            ImortaisHighlightStatusText.Foreground = !string.IsNullOrEmpty(frameError)
                ? Brushes.IndianRed
                : status.State switch
                {
                    HighlightRecorderService.RecorderState.Running => Brushes.LightGreen,
                    HighlightRecorderService.RecorderState.Unavailable => Brushes.IndianRed,
                    HighlightRecorderService.RecorderState.Disabled => Brushes.LightSlateGray,
                    _ => Brushes.Gold
                };
        }

        if (ImortaisHighlightMetricsText != null)
        {
            var mib = status.BufferBytes / 1024d / 1024d;
            var encoder = string.IsNullOrWhiteSpace(status.EncoderName) ? "encoder parado" : status.EncoderName;
            var format = status.Width.HasValue
                ? $"{status.Width}x{status.Height} · {status.Fps} FPS"
                : $"{NormalizeHighlightFps(SettingsController.CurrentSettings.ImortaisHighlightFps)} FPS";
            var audioMib = status.AudioBytes / 1024d / 1024d;
            ImortaisHighlightMetricsText.Text =
                $"Buffer: {status.BufferedDuration.TotalSeconds:0.0}s / 150s · {mib:0.0} MiB / 192 MiB · {format} · {encoder} · frames {status.FramesAccepted} / descartados {status.FramesSkipped} · keyframes {status.CleanPoints} · áudio {status.AudioBufferedDuration.TotalSeconds:0.0}s / {audioMib:0.0} MiB";
        }

        if(ImortaisHighlightMetricsText!=null)
        {
            ImortaisHighlightMetricsText.Text +=
                $" · gatilhos morte {status.AutoDeathTriggers} / abates {status.AutoAbateTriggers} · salvos morte {status.AutoDeathClipsSaved} / massa {status.AutoMassClipsSaved} / abate {status.AutoAbateClipsSaved} · fila {status.AutoQueueCurrent}";
        }

        if (ImortaisSaveTestReplayButton != null)
        {
            ImortaisSaveTestReplayButton.IsEnabled = status.State == HighlightRecorderService.RecorderState.Running
                                                     && status.BufferedDuration >= TimeSpan.FromSeconds(2);
        }
    }

    private async void ImortaisBackgroundRecording_Click(object sender, RoutedEventArgs e)
    {
        if (ImortaisBackgroundRecordingButton == null) return;

        ImortaisBackgroundRecordingButton.IsEnabled = false;
        try
        {
            var settings = SettingsController.CurrentSettings;
            settings.IsImortaisBackgroundRecordingEnabled = !settings.IsImortaisBackgroundRecordingEnabled;

            if (settings.IsImortaisBackgroundRecordingEnabled)
            {
                _albionGameProcessMonitor.SetMonitoringEnabled(true);
                _highlightRecorder.Enable(
                    NormalizeHighlightFps(settings.ImortaisHighlightFps),
                    settings.IsImortaisAutoSaveAbatesEnabled,
                settings.IsImortaisAutoSaveDeathsEnabled,
                settings.IsImortaisAutoSaveMassAbatesEnabled);
            }
            else
            {
                _highlightRecorder.Disable();
            }

            await SettingsController.SaveSettingsAsync();
            _albionGameProcessMonitor.SetMonitoringEnabled(AlbionGameProcessMonitor.IsMonitoringRequired(settings));
        }
        finally
        {
            UpdateImortaisBackgroundRecordingUi();
            ImortaisBackgroundRecordingButton.IsEnabled = true;
        }
    }

    private void UpdateEconomyPilotUi()
    {
        if (PrivateMarketCheckBox != null) PrivateMarketCheckBox.IsChecked = PrivateMarketCapture.Enabled;
        if (PrivateMarketStatusText != null)
            PrivateMarketStatusText.Text = PrivateMarketCapture.Status;
    }

    private void PrivateMarket_Click(object sender, RoutedEventArgs e)
    {
        PrivateMarketCapture.SetEnabled(PrivateMarketCheckBox.IsChecked == true);
        UpdateEconomyPilotUi();
    }

    private void LocalOverlayToggle_Click(object sender, RoutedEventArgs e)
    {
        if (LocalLiveOverlay.Running)
        {
            LocalLiveOverlay.Stop();
            LocalOverlayToggle.Content = "INICIAR PLACAR OBS";
            OverlayProfitCheckBox.IsEnabled = true;
            OverlayEconomyCheckBox.IsEnabled = true;
            LocalOverlayStatusText.Text = "Desligado · dados locais";
            return;
        }
        if (!LocalLiveOverlay.Start(OverlayProfitCheckBox.IsChecked == true, OverlayEconomyCheckBox.IsChecked == true))
        {
            LocalOverlayStatusText.Text = "Não foi possível abrir a porta local 17843.";
            return;
        }
        OverlayProfitCheckBox.IsEnabled = false;
        OverlayEconomyCheckBox.IsEnabled = false;
        LocalOverlayToggle.Content = "PARAR PLACAR OBS";
        LocalOverlayStatusText.Text = "Ativo somente neste PC. Copie a URL para uma fonte Navegador no OBS.";
    }

    private void LocalOverlayCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!LocalLiveOverlay.Running) { LocalOverlayStatusText.Text = "Inicie o placar primeiro."; return; }
        try { System.Windows.Clipboard.SetText(LocalLiveOverlay.Url); LocalOverlayStatusText.Text = "URL copiada · use uma fonte Navegador 1920 × 110."; }
        catch { LocalOverlayStatusText.Text = "Não foi possível copiar a URL."; }
    }

    private void LocalOverlayReset_Click(object sender, RoutedEventArgs e)
    {
        if (LocalLiveOverlay.Running)
        {
            LocalLiveOverlay.Reset();
            LocalOverlayStatusText.Text = "Placar zerado. Histórico preservado.";
            if (HistoryStatus != null) HistoryStatus.Text = "Placar da live zerado. Histórico preservado. Atualize para consultar os totais.";
        }
        else if (HistoryStatus != null) HistoryStatus.Text = "Placar OBS desligado. Histórico preservado.";
    }

    private void LocalOverlayCost_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(OverlayConsumablesInput.Text.Trim(), out var silver) || silver < 0)
        { LocalOverlayStatusText.Text = "Informe um número inteiro de prata, inclusive 0."; return; }
        if (!LocalLiveOverlay.AddConsumableCost(silver))
        { LocalOverlayStatusText.Text = "Inicie o placar com os custos habilitados e entre no Albion para lançar o valor."; return; }
        OverlayConsumablesInput.Clear();
        LocalOverlayStatusText.Text = "Custo manual adicionado: " + silver.ToString("N0") + " prata.";
    }

    private async void PersonalHistory_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshPersonalHistoryAsync();
    }

    private async void PersonalHistoryRefresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshPersonalHistoryAsync();
    }

    private async System.Threading.Tasks.Task RefreshPersonalHistoryAsync()
    {
        if (HistoryRefresh == null || !HistoryRefresh.IsEnabled) return;
        HistoryRefresh.IsEnabled = false;
        try
        {
            var selected = HistoryProfile.SelectedItem as ActivityProfile;
            var current = PersonalActivityHistory.CurrentProfile();
            var ledger = PersonalActivityHistory.Ledger;
            await ledger.FlushAsync();
            var profiles = (await System.Threading.Tasks.Task.Run(() => ledger.Profiles())).ToList();
            if (current != null && !profiles.Contains(current)) profiles.Add(current);
            HistoryProfile.ItemsSource = profiles;
            selected = selected != null && profiles.Contains(selected) ? selected
                : current ?? profiles.FirstOrDefault();
            HistoryProfile.SelectedItem = selected;
            if (selected == null)
            {
                HistoryRows.ItemsSource = null;
                HistoryStatus.Text = "Nenhum evento registrado. Entre no Albion e jogue normalmente.";
                return;
            }
            var since = HistoryPeriod.SelectedIndex switch
            {
                0 => DateTimeOffset.UtcNow.AddDays(-7),
                1 => DateTimeOffset.UtcNow.AddDays(-30),
                _ => DateTimeOffset.MinValue
            };
            var result = await System.Threading.Tasks.Task.Run(() =>
            {
                var latest = new System.Collections.Generic.Queue<PersonalActivityEntry>();
                long loot = 0, chests = 0, kills = 0, deaths = 0, unknownLoot = 0;
                decimal knownValue = 0;
                foreach (var row in ledger.Read(selected, since))
                {
                    switch (row.Kind)
                    {
                        case "Saque":
                            loot++;
                            if (row.EstimatedSilver is { } value) knownValue += value;
                            else unknownLoot++;
                            break;
                        case "Baú": chests++; break;
                        case "Abate": kills++; break;
                        case "Morte": deaths++; break;
                    }
                    latest.Enqueue(row);
                    if (latest.Count > 500) latest.Dequeue();
                }
                return (Rows: latest.OrderByDescending(r => r.AtUtc).ToArray(), loot, chests, kills, deaths, unknownLoot, knownValue);
            });
            HistoryRows.ItemsSource = result.Rows;
            HistoryStatus.Text = $"Saques: {result.loot:N0} · Baús: {result.chests:N0} · Abates: {result.kills:N0} · Mortes: {result.deaths:N0} · Saque com preço: {result.knownValue:N0} prata · Sem preço: {result.unknownLoot:N0}. Até 500 eventos recentes na tabela."
                + (ledger.Errors > 0 ? $" Atenção: {ledger.Errors:N0} falhas de gravação nesta execução." : "");
        }
        catch { HistoryStatus.Text = "Não foi possível ler o histórico local. Os arquivos não foram apagados."; }
        finally { HistoryRefresh.IsEnabled = true; }
    }

    private void PersonalHistoryFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(PersonalActivityHistory.DirectoryPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PersonalActivityHistory.DirectoryPath) { UseShellExecute = true });
        }
        catch { HistoryStatus.Text = "Não foi possível abrir a pasta do histórico."; }
    }

    private void ImortaisTopDps_Click(object sender, RoutedEventArgs e)
    {
        ImortaisEventBridge.SetTopDpsParticipation(ImortaisTopDpsCheckBox?.IsChecked == true);
        UpdateImortaisTopDpsUi();
    }

    private void UpdateImortaisTopDpsUi()
    {
        var on = ImortaisEventBridge.IsTopDpsParticipationEnabled;
        if (ImortaisTopDpsCheckBox != null) ImortaisTopDpsCheckBox.IsChecked = on;
        if (ImortaisTopDpsStatusText == null) return;
        ImortaisTopDpsStatusText.Text = !on
            ? "Apuração desligada neste PC."
            : ImortaisEventBridge.IsPaired
                ? "Apuração ligada: dano em mobs da DG Avaloniana será enviado ao War Room da guilda do personagem."
                : "Apuração ligada, mas este PC ainda não está ativado em uma guilda: nada é enviado.";
        ImortaisTopDpsStatusText.Foreground = on && ImortaisEventBridge.IsPaired ? Brushes.LimeGreen : (System.Windows.Media.Brush)FindResource("SolidColorBrush.Text.4");
    }

    private async void ImortaisAutoSaveOption_Click(object sender,RoutedEventArgs e)
    {
        var settings=SettingsController.CurrentSettings;
        settings.IsImortaisAutoSaveAbatesEnabled=ImortaisAutoSaveAbatesCheckBox?.IsChecked!=false;
        settings.IsImortaisAutoSaveDeathsEnabled=ImortaisAutoSaveDeathsCheckBox?.IsChecked==true;
        settings.IsImortaisAutoSaveMassAbatesEnabled=ImortaisAutoSaveMassAbatesCheckBox?.IsChecked==true;
        _highlightRecorder.UpdateTriggerOptions(settings.IsImortaisAutoSaveAbatesEnabled,settings.IsImortaisAutoSaveDeathsEnabled,settings.IsImortaisAutoSaveMassAbatesEnabled);
        await SettingsController.SaveSettingsAsync();
        UpdateImortaisBackgroundRecordingUi();
    }

    private async void ImortaisHighlightFps_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_highlightRecorder == null || ImortaisHighlightFpsCombo?.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
        {
            return;
        }

        if (!int.TryParse(item.Tag?.ToString(), out var fps)) return;
        fps = NormalizeHighlightFps(fps);
        var settings = SettingsController.CurrentSettings;
        if (NormalizeHighlightFps(settings.ImortaisHighlightFps) == fps) return;

        settings.ImortaisHighlightFps = fps;
        await SettingsController.SaveSettingsAsync();

        if (settings.IsImortaisBackgroundRecordingEnabled)
        {
            _highlightRecorder.Disable();
            _highlightRecorder.Enable(
                fps,
                settings.IsImortaisAutoSaveAbatesEnabled,
                settings.IsImortaisAutoSaveDeathsEnabled,
                settings.IsImortaisAutoSaveMassAbatesEnabled);
        }
        UpdateImortaisBackgroundRecordingUi();
    }

    private async void ImortaisSaveTestReplay_Click(object sender, RoutedEventArgs e)
    {
        if (ImortaisSaveTestReplayButton == null) return;
        ImortaisSaveTestReplayButton.IsEnabled = false;
        try
        {
            ImortaisHighlightStatusText.Text = "Salvando replay de teste…";
            ImortaisHighlightStatusText.Foreground = Brushes.Gold;
            var path = await _highlightRecorder.SaveTestReplayAsync();
            ImortaisHighlightStatusText.Text = "Replay salvo: " + path;
            ImortaisHighlightStatusText.Foreground = Brushes.LimeGreen;
        }
        catch (Exception ex)
        {
            ImortaisHighlightStatusText.Text = "Falha ao salvar replay: " + ex.Message;
            ImortaisHighlightStatusText.Foreground = Brushes.IndianRed;
        }
        finally
        {
            UpdateImortaisBackgroundRecordingUi();
        }
    }

    private async void ImortaisPairing_Click(object sender, RoutedEventArgs e)
    {
        var code = ImortaisPairingCodeTextBox?.Text?.Trim() ?? string.Empty;
        if (code.Length != 6 || !int.TryParse(code, out _))
        {
            ImortaisPairingStatusText.Text = "Informe o código de 6 dígitos.";
            ImortaisPairingStatusText.Foreground = Brushes.IndianRed;
            return;
        }

        ImortaisPairingButton.IsEnabled = false;
        ImortaisPairingStatusText.Text = "Ativando...";
        ImortaisPairingStatusText.Foreground = Brushes.Gold;
        try
        {
            var playerName = _mainWindowViewModel?.UserTrackingBindings?.Username;
            var serverUrl = GuildIdentity.ResolveServerUrl(GuildServerComboBox?.Text);
            if (serverUrl == null)
            {
                ImortaisPairingStatusText.Text = "Escolha a guilda ou informe o endereço https do War Room dela.";
                ImortaisPairingStatusText.Foreground = Brushes.IndianRed;
                return;
            }
            var result = await ImortaisEventBridge.PairAsync(code, playerName, serverUrl);
            ImortaisPairingStatusText.Text = result.Message;
            ImortaisPairingStatusText.Foreground = result.Success ? Brushes.LimeGreen : Brushes.IndianRed;
            if (result.Success)
            {
                ImortaisPairingCodeTextBox.Clear();
                UpdateImortaisStatus();
            }
        }
        finally
        {
            ImortaisPairingButton.IsEnabled = true;
        }
    }

    private async void ImortaisCheckForUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (AutoUpdateController.IsUpdateCheckRunning)
        {
            _ = MessageBox.Show(
                "Já existe uma verificação de atualização em andamento.",
                "Guild Combat Client",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var button = sender as System.Windows.Controls.Button;
        if (button != null)
        {
            button.IsEnabled = false;
        }

        try
        {
            await AutoUpdateController.CheckForUpdatesAsync();
        }
        finally
        {
            if (button != null)
            {
                button.IsEnabled = true;
            }

            UpdateImortaisStatus();
        }
    }

    // Called by App.OnStartup only AFTER toolLoadingWindow.Close() in its finally.
    // No modal is launched from Loaded or from a hidden/minimized tray window.
    public void ScheduleImortaisDeathReviewPilotNoticeAfterStartup()
    {
        if (_imortaisPilotSplashClosed) return;
        _imortaisPilotSplashClosed = true;
        if (SettingsController.CurrentSettings.HasSeenImortaisDeathReviewCorePilotNotice) return;

        IsVisibleChanged += ImortaisPilotWindow_OnIsVisibleChanged;
        StateChanged += ImortaisPilotWindow_OnStateChanged;
        QueueImortaisPilotNoticeWhenVisible();
    }

    private void ImortaisPilotWindow_OnIsVisibleChanged(object sender,
        DependencyPropertyChangedEventArgs args) => QueueImortaisPilotNoticeWhenVisible();

    private void ImortaisPilotWindow_OnStateChanged(object? sender, EventArgs args) =>
        QueueImortaisPilotNoticeWhenVisible();

    private bool CanPresentImortaisPilotNotice() =>
        DeathReviewStartupNoticePolicy.CanShow(
            _imortaisPilotSplashClosed, IsVisible,
            WindowState == WindowState.Minimized,
            SettingsController.CurrentSettings.HasSeenImortaisDeathReviewCorePilotNotice);

    private void QueueImortaisPilotNoticeWhenVisible()
    {
        if (_imortaisPilotNoticeQueued || _imortaisPilotNoticeShowing ||
            !CanPresentImortaisPilotNotice()) return;

        _imortaisPilotNoticeQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            _imortaisPilotNoticeQueued = false;
            if (!CanPresentImortaisPilotNotice() || _imortaisPilotNoticeShowing) return;
            _ = ShowImortaisDeathReviewPilotNoticeIfNeededAsync();
        }));
    }

    private async System.Threading.Tasks.Task ShowImortaisDeathReviewPilotNoticeIfNeededAsync()
    {
        var settings = SettingsController.CurrentSettings;
        if (!CanPresentImortaisPilotNotice() || _imortaisPilotNoticeShowing) return;
        _imortaisPilotNoticeShowing = true;

        try
        {
            // Bring the parent window to the foreground before its owned dialog.
            Activate();
            Log.Information("IMORTAIS core pilot notice opened after splash closure.");
            var choice = MessageBox.Show(
                this,
                "PILOTO CORE - DEATH REVIEW PRÉ-HABILITADO\n\n" +
                "Nesta atualização, o registro LOCAL dos 45 segundos anteriores à sua própria morte está pré-habilitado. " +
                "Ele pode registrar nomes e IDs observados, dano/vida, índices de habilidades, " +
                "equipamentos e formatos de eventos Photon (sem valores brutos de casts).\n\n" +
                "Os dados ficam somente neste computador, em até 30 arquivos JSON na pasta DeathReview. " +
                "NÃO são enviados automaticamente ao War Room nem à liderança. " +
                "Não grava vídeo por causa desta opção.\n\n" +
                "Você pode desligar a qualquer momento no botão DEATH REVIEW. " +
                "Deseja MANTER o Death Review ligado para o piloto?",
                "Guild Combat Client - Aviso da atualização v0.6.4",
                MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (choice != MessageBoxResult.Yes)
            {
                settings.IsImortaisDeathReviewEnabled = false;
                DeathCombatReviewCapture.Reset();
            }

            settings.HasSeenImortaisDeathReviewCorePilotNotice = true;
            // Asynchronous save: do not block the WPF dispatcher on I/O.
            await SettingsController.SaveSettingsAsync();
            UpdateImortaisDeathReviewUi();
            Log.Information("IMORTAIS core pilot notice acknowledged. DeathReviewEnabled={Enabled}",
                DeathCombatReviewCapture.IsEnabled);
        }
        catch (Exception ex)
        {
            // Failure must not hold up the main window or mark the notice accepted.
            Log.Error(ex, "IMORTAIS core pilot notice failed after startup.");
            UpdateImortaisDeathReviewUi();
        }
        finally
        {
            _imortaisPilotNoticeShowing = false;
            if (SettingsController.CurrentSettings.HasSeenImortaisDeathReviewCorePilotNotice)
            {
                IsVisibleChanged -= ImortaisPilotWindow_OnIsVisibleChanged;
                StateChanged -= ImortaisPilotWindow_OnStateChanged;
            }
        }
    }

    private void UpdateImortaisDeathReviewUi()
    {
        if (ImortaisDeathReviewToggleButton == null) return;
        var settings = SettingsController.CurrentSettings;
        var awaitingNotice = settings.IsImortaisDeathReviewEnabled
                             && !settings.HasSeenImortaisDeathReviewCorePilotNotice;
        var enabled = DeathCombatReviewCapture.IsEnabled;
        ImortaisDeathReviewToggleButton.Content = awaitingNotice
            ? "DEATH REVIEW: AVISO PENDENTE"
            : enabled ? "DEATH REVIEW: LIGADO" : "DEATH REVIEW: DESLIGADO";
        ImortaisDeathReviewToggleButton.Foreground = enabled ? Brushes.LightGreen : Brushes.Gold;
    }

    private async void ImortaisDeathReviewToggle_Click(object sender, RoutedEventArgs e)
    {
        var settings = SettingsController.CurrentSettings;
        var enable = !settings.IsImortaisDeathReviewEnabled;
        if (enable)
        {
            var confirm = MessageBox.Show(
                "Ativar o relatório LOCAL dos 45 segundos anteriores à SUA morte?\n\n" +
                "Serão registrados nomes e IDs de jogadores observados, variações de vida, índices de habilidades " +
                "e um retrato do equipamento. Os índices ainda NÃO identificam Q/W/E nem comprovam cooldown.\n\n" +
                "Os relatórios permanecem neste computador, sem envio ao War Room. Até 30 JSONs serão mantidos.",
                "IMORTAIS - Death Combat Review", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        settings.IsImortaisDeathReviewEnabled = enable;
        if (!enable) DeathCombatReviewCapture.Reset();
        await SettingsController.SaveSettingsAsync();
        UpdateImortaisDeathReviewUi();
    }

    private void ImortaisOpenDeathReviewFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = DeathCombatReviewCapture.Folder;
            Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception error)
        {
            MessageBox.Show("Falha ao abrir os relatórios: " + error.Message,
                "Guild Combat Client", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateImortaisGuildDumpUi()
    {
        if (ImortaisGuildDumpToggleButton == null) return;
        var enabled = ImortaisEventBridge.IsGuildProbeLocalDiagnosticsEnabled;
        ImortaisGuildDumpToggleButton.Content = enabled
            ? "GUILD DUMPS: LIGADO"
            : "GUILD DUMPS: DESLIGADO";
        ImortaisGuildDumpToggleButton.Foreground = enabled ? Brushes.LightGreen : Brushes.Gold;
    }

    private void ImortaisGuildDumpToggle_Click(object sender, RoutedEventArgs e)
    {
        var enable = !ImortaisEventBridge.IsGuildProbeLocalDiagnosticsEnabled;
        if (enable)
        {
            var choice = MessageBox.Show(
                "Ativar diagnóstico LOCAL dos rankings Guild Challenge e Guild Might?\n\n" +
                "Might continua sendo enviado ao War Room enquanto um dump é salvo localmente. Challenge e temporada também seguem na telemetria normal. " +
                "Os arquivos podem conter nomes e identificadores de jogadores.\n\n" +
                "Clique em ABRIR PASTA DE DUMPS para localizar os arquivos.",
                "IMORTAIS - diagnóstico de Guilda",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (choice != MessageBoxResult.Yes) return;
        }

        try
        {
            ImortaisEventBridge.SetGuildProbeLocalDiagnosticsEnabled(enable);
            UpdateImortaisGuildDumpUi();
        }
        catch (Exception error)
        {
            MessageBox.Show("Não foi possível salvar a opção de diagnóstico: " + error.Message,
                "Guild Combat Client", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImortaisOpenGuildDumps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = Path.Combine(ImortaisTelemetryConfig.DirectoryPath, "Diagnostics");
            Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception error)
        {
            MessageBox.Show("Não foi possível abrir a pasta de dumps: " + error.Message,
                "Guild Combat Client", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportImortaisEventDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = Path.Combine(ImortaisTelemetryConfig.DirectoryPath, "Diagnostics");
            Directory.CreateDirectory(directory);

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Exportar diagnóstico de códigos de eventos Photon",
                Filter = "Diagnóstico JSON (*.json)|*.json",
                DefaultExt = ".json",
                AddExtension = true,
                InitialDirectory = directory,
                FileName = $"imortais-photon-event-codes-{DateTime.Now:yyyyMMdd-HHmmss}.json",
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(this) != true) return;

            // Só dados agregados e formato dos parâmetros, nunca payload nem IDs.
            var json = ImortaisPhotonEventDiagnostics.ExportJson();
            File.WriteAllText(dialog.FileName, json, new UTF8Encoding(false));
            MessageBox.Show(
                "Diagnóstico de eventos exportado. Entre e saia de uma PT e saqueie um item antes de enviar o arquivo para análise. " +
                "O JSON contém somente códigos, contagens e tipos/tamanhos dos parâmetros.",
                "Guild Combat Client",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception error)
        {
            MessageBox.Show("Falha ao exportar diagnóstico de eventos: " + error.Message,
                "Guild Combat Client", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateImortaisVpnUi()
    {
        if (ImortaisVpnAssistToggleButton is null) return;
        var enabled = SettingsController.CurrentSettings.IsImortaisVpnCaptureAssistEnabled;
        var capture = VpnCaptureAssistDiagnostics.Snapshot(
            enabled, ImortaisEventBridge.GetStatus().GameDetected == true);
        ImortaisVpnAssistToggleButton.Content = enabled ? "USO VPN: SIM" : "USO VPN: NÃO";
        ImortaisVpnAssistToggleButton.Foreground = enabled ? Brushes.LightGreen : Brushes.Gold;
        ImortaisVpnRescanButton.IsEnabled = enabled;
        ImortaisVpnCaptureStatusText.Text =
            capture.State +
            $" · interface ativa: {capture.SelectedAdapter ?? "não definida"}" +
            $" · interfaces candidatas: {capture.CandidateAdapterCount}" +
            $" · eventos decodificados: {capture.DecodedEvents}" +
            $" · {VpnCaptureAssistDiagnostics.DescribeCapturePaths()}" +
            $" · reexames manuais: {capture.UserRescans}" +
            $" · sondagens VPN: {capture.ProbeStarts} · confirmadas: {capture.ProbeConfirmed} · revertidas: {capture.ProbeReverted}";
    }

    private async void ImortaisVpnAssistToggle_Click(object sender, RoutedEventArgs e)
    {
        var settings = SettingsController.CurrentSettings;
        settings.IsImortaisVpnCaptureAssistEnabled = !settings.IsImortaisVpnCaptureAssistEnabled;
        try
        {
            await SettingsController.SaveSettingsAsync();
        }
        catch (Exception error)
        {
            settings.IsImortaisVpnCaptureAssistEnabled = !settings.IsImortaisVpnCaptureAssistEnabled;
            Log.Error(error, "Failed to persist local VPN capture assist setting");
        }
        // Opens (SIM) or closes (NÃO) the loopback adapter without restarting the app.
        LibpcapPacketProvider.RequestCaptureReopenForSettingsChange();
        UpdateImortaisVpnUi();
    }

    private void ImortaisVpnRescan_Click(object sender, RoutedEventArgs e)
    {
        if (!SettingsController.CurrentSettings.IsImortaisVpnCaptureAssistEnabled) return;
        var accepted = LibpcapPacketProvider.RequestUserCaptureRescan();
        UpdateImortaisVpnUi();
        MessageBox.Show(this,
            accepted
                ? "Solicitado reexame das interfaces Npcap. O cliente tentará reabrir a captura sem reiniciar o aplicativo. Aguarde alguns segundos antes de verificar os eventos."
                : "A captura Npcap não está ativa. Abra o Albion e inicie o rastreamento antes de solicitar um reexame.",
            "IMORTAIS - Captura com VPN", MessageBoxButton.OK,
            accepted ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private static string DescribeProcessMemory()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            const double mib = 1024 * 1024;
            return $"em uso {process.WorkingSet64 / mib:F0} MiB · privada {process.PrivateMemorySize64 / mib:F0} MiB · " +
                   $"heap .NET {GC.GetTotalMemory(false) / mib:F0} MiB (comprometido {gc.TotalCommittedBytes / mib:F0} MiB)";
        }
        catch (Exception ex)
        {
            return "indisponível (" + ex.GetType().Name + ")";
        }
    }

    private void CopyImortaisDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var status = ImortaisEventBridge.GetStatus();
        var partyCount = Math.Max(0, _mainWindowViewModel?.PartyMemberNumber ?? 0);
        var builder = new StringBuilder();

        builder.AppendLine("GUILD COMBAT CLIENT - DIAGNÓSTICO");
        builder.AppendLine("Build: " + ImortaisBuildIdentity.Display);
        builder.AppendLine("Memória: " + DescribeProcessMemory());
        builder.AppendLine("War Room da guilda: " + ImortaisEventBridge.CurrentGuildName + " · " + ImortaisEventBridge.CurrentGuildLink.Text);
        builder.AppendLine("Pareamentos: " + (ImortaisEventBridge.PairedGuildLabels.Count == 0 ? "nenhum" : string.Join(", ", ImortaisEventBridge.PairedGuildLabels)));
        builder.AppendLine($"Guild dumps locais: {(ImortaisEventBridge.IsGuildProbeLocalDiagnosticsEnabled ? "ATIVADOS" : "DESLIGADOS")}");
        builder.AppendLine($"Death Review local: {(DeathCombatReviewCapture.IsEnabled ? "ATIVADO" : "DESLIGADO")} · último relatório {DeathCombatReviewCapture.LastSavedPath ?? "nenhum"} · erro {DeathCombatReviewCapture.LastError ?? "nenhum"}");
        builder.AppendLine($"Guild Might: enviados {status.GuildMightSentAttempts} · aceitos pelo servidor {status.GuildMightServerAccepted} · rejeitados/erros {status.GuildMightRejectedAttempts} · pendentes {status.GuildMightPending}");
        var vpn = VpnCaptureAssistDiagnostics.Snapshot(
            SettingsController.CurrentSettings.IsImortaisVpnCaptureAssistEnabled,
            status.GameDetected == true);
        builder.AppendLine($"Captura VPN: {(vpn.Enabled ? "MODO ASSISTIDO" : "NORMAL")} · {vpn.State}");
        builder.AppendLine($"Npcap: adaptador {vpn.SelectedAdapter ?? "não identificado"} · candidatos {vpn.CandidateAdapterCount} · pacotes candidatos {vpn.CandidatePackets} · eventos Photon decodificados {vpn.DecodedEvents}");
        builder.AppendLine($"Caminhos de captura: {VpnCaptureAssistDiagnostics.DescribeCapturePaths()}");
        builder.AppendLine($"Recuperação Npcap: mudanças de rede {vpn.NetworkChanges} · reexames solicitados {vpn.UserRescans} · tentativas de reabertura {vpn.RecoveryAttempts} · testes de outra interface {vpn.ProbeStarts} · confirmados por Photon {vpn.ProbeConfirmed} · revertidos {vpn.ProbeReverted}");
        builder.AppendLine($"Último pacote candidato: {(vpn.LastCandidateUtc.HasValue ? vpn.LastCandidateUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")} · último evento decodificado: {(vpn.LastDecodedEventUtc.HasValue ? vpn.LastDecodedEventUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")}");
        builder.AppendLine($"Versão: v{GetCombatClientVersion()}");
        builder.AppendLine($"Updater: {AutoUpdateController.LastUpdateCheckStatus}");
        builder.AppendLine($"Última checagem: {(AutoUpdateController.LastUpdateCheckUtc.HasValue ? AutoUpdateController.LastUpdateCheckUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "não realizada")}");
        builder.AppendLine($"War Room: {(status.WarRoomConnected ? "CONECTADO" : "DESCONECTADO")}");
        builder.AppendLine($"Jogador: {(string.IsNullOrWhiteSpace(status.PlayerName) ? "não identificado" : status.PlayerName)}");
        builder.AppendLine($"CTA: {(!string.IsNullOrWhiteSpace(status.CtaTime) ? status.CtaTime : !string.IsNullOrWhiteSpace(status.CtaEventId) ? status.CtaEventId : "nenhum")}");
        builder.AppendLine($"Party atual detectada: {partyCount}");
        builder.AppendLine($"Último party snapshot: {(status.LastPartySnapshotAtUtc.HasValue ? status.LastPartySnapshotAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")} / {status.LastPartyMemberCount} membros");
        builder.AppendLine($"Party snapshots repetidos ignorados: {status.PartySnapshotDeduplicatedCount}");
        builder.AppendLine($"Último heartbeat enfileirado: {(status.LastHeartbeatEnqueuedUtc.HasValue ? status.LastHeartbeatEnqueuedUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")}");
        builder.AppendLine($"Albion detectado: {(status.GameDetected == true ? "SIM" : status.GameDetected == false ? "NÃO" : "INDEFINIDO")}");
        builder.AppendLine($"Gravação em segundo plano: {(SettingsController.CurrentSettings.IsImortaisBackgroundRecordingEnabled ? "SIM" : "NÃO")}");
        var highlight = _highlightRecorder.Snapshot();
        builder.AppendLine($"Highlights: {highlight.State} · {highlight.BufferedDuration.TotalSeconds:0.0}s · {highlight.BufferBytes / 1024d / 1024d:0.0} MiB · {highlight.Width}x{highlight.Height} · {highlight.Fps} FPS");
        var gopEfetivo=highlight.EffectiveGopFrames>0?$"{highlight.EffectiveGopFrames} frames/keyframe":"aguardando 2 keyframes";
        builder.AppendLine($"Encoder highlights: {highlight.EncoderName ?? "nenhum"} · frames {highlight.FramesAccepted} / descartados {highlight.FramesSkipped} · keyframes {highlight.CleanPoints} · GOP efetivo {gopEfetivo} · alvo {highlight.TargetGopFrames?.ToString() ?? "n/d"} · NV12 em uso {highlight.Nv12SurfacesInUse}/{highlight.Nv12PoolCapacity}");
        var retention=highlight.WgcReceived>0?100d*highlight.EncoderSubmitted/highlight.WgcReceived:0;
        builder.AppendLine($"Pipeline highlights: WGC recebidos {highlight.WgcReceived} · pacer rejeitou {highlight.PacerRejected} · FrameBusy {highlight.FrameBusyCallbacks} · tamanho mudou {highlight.ContentSizeChanged} · NV12 pool cheio {highlight.Nv12PoolFull} · enviados encoder {highlight.EncoderSubmitted} · codificados {highlight.EncodedSamples}");
        builder.AppendLine($"FPS highlights (10s): WGC {highlight.WgcFps10s:0.0} · submit {highlight.SubmitFps10s:0.0} · encoded {highlight.EncodedFps10s:0.0} · retenção submit/WGC {retention:0.0}%");
        builder.AppendLine($"Intervalo WGC (10s): mín {highlight.WgcIntervalMinMs:0.00} ms · médio {highlight.WgcIntervalAverageMs:0.00} ms · máx {highlight.WgcIntervalMaxMs:0.00} ms");
        builder.AppendLine($"Erros pipeline: WGC_SURFACE {highlight.WgcSurfaceErrors} · BGRA_TO_NV12 {highlight.BgraToNv12Errors} · H264_WRITE_SAMPLE {highlight.H264WriteErrors} · FRAME_PIPELINE {highlight.FramePipelineErrors}");
        builder.AppendLine($"Auto highlights: gatilhos {highlight.AutoTriggersReceived} · coalescidos {highlight.AutoTriggersCoalesced} · dedup {highlight.AutoTriggersDeduplicated} · pressão desc {highlight.AutoTriggersDroppedPressure} · salvos {highlight.AutoClipsSaved} · falhos {highlight.AutoClipsFailed} · fila atual {highlight.AutoQueueCurrent}");
        builder.AppendLine($"Gatilhos por tipo: morte própria {highlight.AutoDeathTriggers} · abates próprios {highlight.AutoAbateTriggers}");
        builder.AppendLine($"Clipes salvos: mortes {highlight.AutoDeathClipsSaved} · abates em massa {highlight.AutoMassClipsSaved} · abates próprios {highlight.AutoAbateClipsSaved}");
        builder.AppendLine($"Pressão highlights: inbox {highlight.TriggerInboxCurrent}/{MaxTriggerInboxForDiagnostics()} (pico {highlight.TriggerInboxPeak}) · snapshots ativos sessão {highlight.ActiveSnapshotOperations} · adiados {highlight.SnapshotPressureDeferrals} · memória snapshots {highlight.DetachedSnapshotBytes/1024d/1024d:0.0} MiB (pico {highlight.DetachedSnapshotPeakBytes/1024d/1024d:0.0} MiB)");
        builder.AppendLine($"Disco highlights: {highlight.HighlightFolderBytes/1024d/1024d/1024d:0.00} GiB / {highlight.HighlightQuotaBytes/1024d/1024d/1024d:0.00} GiB · tempos saves {highlight.RecentSaveDurations}");
        builder.AppendLine($"Impacto último save: snapshot {highlight.LastSnapshotMilliseconds:0.0} ms · FrameBusy Δ{highlight.LastSaveFrameBusyDelta} · WGC máx antes {highlight.LastSaveWgcMaxBeforeMs:0.00} ms / depois {highlight.LastSaveWgcMaxAfterMs:0.00} ms");
        builder.AppendLine($"Áudio highlights: {highlight.AudioStatus} · {highlight.AudioBufferedDuration.TotalSeconds:0.0}s · {highlight.AudioBytes / 1024d / 1024d:0.0} MiB · pacotes {highlight.AudioPackets} · lacunas detectadas {highlight.AudioGapsDetected}" +
                           (string.IsNullOrWhiteSpace(highlight.AudioError) ? string.Empty : $" · erro {highlight.AudioError}"));
        builder.AppendLine($"Borda highlights: API={(highlight.BorderPropertyAvailable ? "SIM" : "NÃO")} · pedido sem borda={(highlight.BorderlessRequestAccepted ? "ACEITO" : "NÃO/INDISPONÍVEL")}");
        builder.AppendLine($"Último replay: {highlight.LastSavedPath ?? "nenhum"}");
        builder.AppendLine($"Último erro highlights: {(highlight.LastCaptureError is null ? "nenhum" : $"[{highlight.LastCaptureErrorStage ?? "FRAME"}] {highlight.LastCaptureError}")}");
        builder.AppendLine($"Guild Presence: {status.GuildPresenceProbeCount} eventos / {status.GuildPresenceDistinctPlayers} jogadores distintos / último {(status.LastGuildPresenceProbeAtUtc.HasValue ? status.LastGuildPresenceProbeAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")}");
        builder.AppendLine($"Guild Might Probe: {status.GuildMightProbeCount} eventos / {status.GuildMightOperationCount} operações / último {(status.LastGuildMightProbeAtUtc.HasValue ? status.LastGuildMightProbeAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")}");
        builder.AppendLine($"Guild Challenge (GetGuildChallengePoints): {status.GuildChallengeProbeCount} eventos enfileirados");
        builder.AppendLine($"Guild Season (GetGvgSeasonContributionByActivity / GetGvgSeasonRankings): {status.GuildSeasonProbeCount} eventos enfileirados");
        builder.AppendLine($"Último contato: {(status.LastSuccessfulContactUtc.HasValue ? status.LastSuccessfulContactUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "nenhum")}");
        builder.AppendLine($"Outbox: {status.PendingEvents} eventos / {FormatByteCount(status.PendingBytes)}");
        builder.AppendLine($"Último erro: {(string.IsNullOrWhiteSpace(status.LastError) ? "nenhum" : status.LastError)}");
        builder.AppendLine("Atividade recente:");
        foreach (var line in status.RecentActivity.Reverse())
        {
            builder.AppendLine("  " + line);
        }

        Clipboard.SetText(builder.ToString());

        _ = MessageBox.Show(
            "Diagnóstico copiado para a área de transferência.",
            "Guild Combat Client",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private static int MaxTriggerInboxForDiagnostics()=>512;

    private static string GetCombatClientVersion()
    {
        var informationalVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            return informationalVersion.Split('+')[0].TrimStart('v', 'V');
        }

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
    }

    private static string FormatRelativeTime(DateTime utc)
    {
        var elapsed = DateTime.UtcNow - utc;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        if (elapsed.TotalSeconds < 60) return $"há {Math.Max(0, (int)elapsed.TotalSeconds)}s";
        if (elapsed.TotalMinutes < 60) return $"há {(int)elapsed.TotalMinutes}min";
        if (elapsed.TotalHours < 24) return $"há {(int)elapsed.TotalHours}h";
        return $"há {(int)elapsed.TotalDays}d";
    }

    private static string FormatByteCount(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024d:0.0} KB";
        return $"{bytes / (1024d * 1024d):0.0} MB";
    }

    private static void SetImortaisStatus(System.Windows.Controls.TextBlock target, string text, Brush color)
    {
        if (target == null) return;
        target.Text = text;
        target.Foreground = color;
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        _windowChromeController.ToggleMaximize();
    }

    private void Grid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _windowChromeController.ToggleMaximizeOnDoubleClick(e);
    }

    private void CopyPartyToClipboard_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var trackingController = ServiceLocator.Resolve<TrackingController>();
        trackingController?.EntityController?.CopyPartyToClipboard();
    }

    private void TatsDropDownOpenClose_PreviewMouseDown(object sender, RoutedEventArgs e)
    {
        _mainWindowViewModel?.SwitchStatsDropDownState();
    }
}