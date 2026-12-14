using System;
using System.Linq;
using NvAPIWrapper;
using NvAPIWrapper.Display;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal sealed class NvidiaResolutionTrial
{
    private DisplayDevice _device;
    private string _monitor;
    private WindowsDisplayModes.DisplayMode _previous;
    private bool _initialized;

    internal bool IsPending => _device is not null;
    internal bool IsVisible => IsPending && WindowsDisplayModes.TryReadCurrent(_monitor, out var mode) &&
                               WindowsDisplayModes.IsProfile(mode.Width, mode.Height);

    internal void Start(string monitor)
    {
        if (IsPending)
            throw new InvalidOperationException("Já existe um teste em andamento.");
        if (!WindowsDisplayModes.TryReadCurrent(monitor, out var mode) ||
            mode.Hertz < 24 || !mode.IsProgressive ||
            mode.Width < WindowsDisplayModes.Width || mode.Height < WindowsDisplayModes.Height)
            throw new InvalidOperationException("Selecione um monitor ativo com modo progressivo de resolução suficiente.");

        if (!_initialized)
        {
            NVIDIA.Initialize();
            _initialized = true;
        }
        var device = new DisplayDevice(monitor);
        if (device.GetCustomResolutions().Any(r => r.Width == WindowsDisplayModes.Width &&
                                                   r.Height == WindowsDisplayModes.Height))
            throw new InvalidOperationException("O driver já tem um perfil 1920 × 800. Habilite-o no aplicativo NVIDIA e verifique novamente.");
        var timing = device.CalculateTiming(WindowsDisplayModes.Width, WindowsDisplayModes.Height, mode.Hertz, false);
        var resolution = new CustomResolution(WindowsDisplayModes.Width, WindowsDisplayModes.Height, 0u, timing);

        _previous = mode;
        _monitor = monitor;
        _device = device;
        // A hardware-only trial would leave the new mode invisible to Windows.
        device.TrialCustomResolution(resolution, hardwareModeSetOnly: false);
    }

    internal void Save()
    {
        if (!IsVisible)
            throw new InvalidOperationException("O Windows não confirmou o modo 1920 × 800 durante o teste.");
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

        _device = null;
        return true;
    }

    internal void Dispose()
    {
        if (_initialized)
            NVIDIA.Unload();
        _initialized = false;
    }

    private bool PreviousModeIsActive() =>
        WindowsDisplayModes.TryReadCurrent(_monitor, out var current) &&
        current.Width == _previous.Width && current.Height == _previous.Height &&
        current.Hertz == _previous.Hertz && current.Flags == _previous.Flags;
}
