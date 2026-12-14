using System;
using System.Linq;
using NvAPIWrapper;
using NvAPIWrapper.Display;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal sealed class NvidiaResolutionTrial
{
    private DisplayDevice _device;
    private string _monitor;
    private PixelSize _target;
    private WindowsDisplayModes.DisplayMode _previous;
    private bool _initialized;

    internal bool IsPending => _device is not null;
    internal PixelSize Target => _target;
    internal bool IsVisible => IsPending && WindowsDisplayModes.TryReadCurrent(_monitor, out var mode) &&
                               WindowsDisplayModes.IsProfile(mode.Width, mode.Height, _target);

    internal void Start(string monitor, PixelSize target)
    {
        if (IsPending)
            throw new InvalidOperationException("Já existe um teste em andamento.");
        var label = AlbionWindowGeometry.Label(target);
        if (!WindowsDisplayModes.TryReadCurrent(monitor, out var mode) ||
            mode.Hertz < 24 || !mode.IsProgressive ||
            mode.Width < target.Width || mode.Height < target.Height)
            throw new InvalidOperationException($"Selecione um monitor ativo, em modo progressivo, que comporte {label}.");

        if (!_initialized)
        {
            NVIDIA.Initialize();
            _initialized = true;
        }
        var device = new DisplayDevice(monitor);
        if (device.GetCustomResolutions().Any(r => r.Width == target.Width && r.Height == target.Height))
            throw new InvalidOperationException($"O driver já tem um perfil {label}. Habilite-o no aplicativo NVIDIA e verifique novamente.");
        var timing = device.CalculateTiming((uint)target.Width, (uint)target.Height, mode.Hertz, false);
        var resolution = new CustomResolution((uint)target.Width, (uint)target.Height, 0u, timing);

        _previous = mode;
        _monitor = monitor;
        _target = target;
        _device = device;
        // If the Client dies during the preview, ask the driver to revert before
        // the process ends; an unsaved trial must not outlive the Client.
        AppDomain.CurrentDomain.UnhandledException += RevertOnExit;
        AppDomain.CurrentDomain.ProcessExit += RevertOnExit;
        try
        {
            // A hardware-only trial would leave the new mode invisible to Windows.
            device.TrialCustomResolution(resolution, hardwareModeSetOnly: false);
        }
        catch
        {
            Forget();
            throw;
        }
    }

    internal void Save()
    {
        if (!IsVisible)
            throw new InvalidOperationException($"O Windows não confirmou o modo {AlbionWindowGeometry.Label(_target)} durante o teste.");
        _device.SaveCustomResolution(isThisOutputIdOnly: true, isThisMonitorOnly: true);
    }

    internal bool Restore()
    {
        if (!IsPending)
            return true;
        if (!PreviousModeIsActive())
            _device.RevertCustomResolution();
        if (!PreviousModeIsActive())
            return false;

        Forget();
        return true;
    }

    internal void Dispose()
    {
        if (_initialized)
            NVIDIA.Unload();
        _initialized = false;
    }

    private void Forget()
    {
        AppDomain.CurrentDomain.UnhandledException -= RevertOnExit;
        AppDomain.CurrentDomain.ProcessExit -= RevertOnExit;
        _device = null;
    }

    private void RevertOnExit(object sender, EventArgs e)
    {
        try
        {
            if (IsPending && !PreviousModeIsActive())
                _device.RevertCustomResolution();
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "NVIDIA display trial could not be reverted on exit");
        }
    }

    private bool PreviousModeIsActive() =>
        WindowsDisplayModes.TryReadCurrent(_monitor, out var current) &&
        current.Width == _previous.Width && current.Height == _previous.Height &&
        current.Hertz == _previous.Hertz && current.Flags == _previous.Flags;
}
