using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal sealed class AlbionWindowProfile
{
    private sealed record Target(int ProcessId, long StartTicks, nint Handle);
    private sealed record Backup(Target Target, PixelRect Bounds);

    private Backup _backup;
    private bool _closing;

    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConfirmInterval = TimeSpan.FromMilliseconds(200);

    internal async Task<string> ApplyAsync(PixelSize? fixedSize)
    {
        var result = RequestApply(fixedSize, out var target, out var work, out var size, out var rollback);
        if (result is not null)
            return rollback ? await FailedApplyAsync(result) : result;

        // The game processes SetWindowPos asynchronously on its own thread and a
        // busy client can take longer than a second, so poll before giving up.
        var confirmed = await WaitUntilAsync(() => VerifyProfile(target, work, size));
        if (_closing)
            return string.Empty;
        if (confirmed)
            return $"Janela do Albion confirmada em {Label(size)}. Confira o campo de visão no jogo.";

        return await FailedApplyAsync($"O Albion não manteve a área útil de {Label(size)}.");
    }

    private string RequestApply(PixelSize? fixedSize, out Target target, out PixelRect work, out PixelSize size, out bool rollback)
    {
        target = null;
        work = default;
        size = default;
        rollback = false;
        using var dpi = new PhysicalPixels();
        if (!dpi.Active)
            return "O Windows não disponibilizou coordenadas físicas para medir a janela.";

        target = FindTarget();
        if (target is null)
            return "Abra uma única janela do Albion e aguarde a entrada no jogo.";
        if (_backup is not null && _backup.Target != target)
        {
            if (IsCurrent(_backup.Target))
                return "Restaure o perfil da janela anterior antes de aplicar em outra.";
            _backup = null;
        }

        if (!TryReadWindow(target, out var bounds, out var client) ||
            !TryReadMonitor(target.Handle, out var monitor) ||
            client.Contains(monitor.Screen))
            return "No Albion, selecione modo Janela, desmaximize e tente novamente.";

        var destination = AlbionWindowGeometry.FitProfile(monitor.Work, bounds, client, fixedSize);
        if (destination is null)
            return fixedSize is { } wanted
                ? $"A área útil desse monitor não comporta {AlbionWindowGeometry.Label(wanted)}. Escolha o tamanho proporcional."
                : $"A área útil desse monitor não comporta o perfil 2,40:1 com pelo menos {AlbionWindowGeometry.MinimumWidth} pixels de largura.";
        var clientWidth = destination.Value.Width - (bounds.Width - client.Width);
        var clientHeight = destination.Value.Height - (bounds.Height - client.Height);
        size = new PixelSize(clientWidth, clientHeight);
        if (AlbionWindowGeometry.Matches(client, size))
            return $"A área útil do Albion já está em {Label(size)}.";
        _backup ??= new Backup(target, bounds);

        work = monitor.Work;
        rollback = !TryMove(target, destination.Value);
        return rollback ? "O Windows recusou o redimensionamento." : null;
    }

    private static bool VerifyProfile(Target target, PixelRect work, PixelSize size)
    {
        using var dpi = new PhysicalPixels();
        if (!dpi.Active || !TryReadWindow(target, out _, out var client) || !AlbionWindowGeometry.Matches(client, size))
            return false;
        // A client as wide as the monitor may sit flush with its edges.
        return client.Left >= work.Left && client.Right <= work.Right &&
               client.Top >= work.Top && client.Bottom <= work.Bottom;
    }

    private async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + ConfirmTimeout;
        while (true)
        {
            await Task.Delay(ConfirmInterval);
            if (_closing)
                return false;
            if (condition())
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;
        }
    }

    private static string Label(PixelSize size) => AlbionWindowGeometry.Label(size) + " (2,40:1)";

    internal async Task<string> RestoreAsync()
    {
        var backup = _backup;
        if (backup is null)
            return "Nenhuma mudança de janela nesta sessão.";
        if (!IsCurrent(backup.Target))
        {
            _backup = null;
            return "A janela original já foi fechada.";
        }
        if (!RequestRestore(backup))
            return "Volte ao modo Janela desmaximizado e tente restaurar novamente.";

        if (await WaitUntilAsync(() => IsRestored(backup)))
        {
            _backup = null;
            return "Tamanho e posição anteriores confirmados.";
        }
        return "A restauração ainda não foi confirmada. Volte ao modo Janela e tente novamente.";
    }

    private static bool IsRestored(Backup backup)
    {
        using var dpi = new PhysicalPixels();
        return dpi.Active && IsCurrent(backup.Target) &&
               GetWindowRect(backup.Target.Handle, out var bounds) && bounds == backup.Bounds;
    }

    internal void RestoreOnClose()
    {
        _closing = true;
        if (_backup is not null)
            RequestRestore(_backup);
    }

    private async Task<string> FailedApplyAsync(string reason) =>
        reason + " " + await RestoreAsync();

    private static bool RequestRestore(Backup backup)
    {
        using var dpi = new PhysicalPixels();
        return dpi.Active && TryReadWindow(backup.Target, out _, out var client) &&
               TryReadMonitor(backup.Target.Handle, out var monitor) &&
               !client.Contains(monitor.Screen) && TryMove(backup.Target, backup.Bounds);
    }

    private static Target FindTarget()
    {
        var processes = Process.GetProcessesByName(AlbionGameProcessMonitor.AlbionGameProcessName);
        try
        {
            Target found = null;
            foreach (var process in processes)
            {
                var handle = process.MainWindowHandle;
                if (handle == 0)
                    continue;
                if (found is not null)
                    return null;
                found = new Target(process.Id, process.StartTime.ToUniversalTime().Ticks, handle);
            }
            return found;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static bool IsCurrent(Target target)
    {
        if (GetWindowThreadProcessId(target.Handle, out var owner) == 0 || owner != target.ProcessId)
            return false;
        try
        {
            using var process = Process.GetProcessById(target.ProcessId);
            return process.StartTime.ToUniversalTime().Ticks == target.StartTicks &&
                   process.MainWindowHandle == target.Handle;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool TryReadWindow(Target target, out PixelRect window, out PixelRect client)
    {
        window = client = default;
        var handle = target.Handle;
        return IsCurrent(target) && !IsIconic(handle) && !IsZoomed(handle) &&
               GetWindowRect(handle, out window) && GetClientOnScreen(handle, out client);
    }

    private static bool GetClientOnScreen(nint handle, out PixelRect result)
    {
        result = default;
        if (!GetClientRect(handle, out var client))
            return false;
        var topLeft = new Point { X = client.Left, Y = client.Top };
        var bottomRight = new Point { X = client.Right, Y = client.Bottom };
        if (!ClientToScreen(handle, ref topLeft) || !ClientToScreen(handle, ref bottomRight))
            return false;
        result = new PixelRect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        return true;
    }

    private static bool TryReadMonitor(nint handle, out MonitorInfo info)
    {
        info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var monitor = MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST
        return monitor != 0 && GetMonitorInfo(monitor, ref info);
    }

    private static bool TryMove(Target target, PixelRect bounds)
    {
        const uint noZOrder = 0x0004;
        const uint noActivate = 0x0010;
        const uint noOwnerZOrder = 0x0200;
        const uint asyncWindowPos = 0x4000;
        return IsCurrent(target) && SetWindowPos(target.Handle, 0, bounds.Left, bounds.Top,
            bounds.Width, bounds.Height, noZOrder | noActivate | noOwnerZOrder | asyncWindowPos);
    }

    private readonly struct PhysicalPixels : IDisposable
    {
        private readonly nint _previous;
        internal bool Active => _previous != 0;
        public PhysicalPixels() => _previous = SetThreadDpiAwarenessContext(-4); // Per Monitor v2
        public void Dispose()
        {
            if (Active)
                SetThreadDpiAwarenessContext(_previous);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Screen;
        public PixelRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int owner);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out PixelRect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out PixelRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after,
        int x, int y, int width, int height, uint flags);
}
