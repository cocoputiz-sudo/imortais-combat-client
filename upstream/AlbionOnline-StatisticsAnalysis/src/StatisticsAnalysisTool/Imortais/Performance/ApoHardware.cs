using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal static class ApoHardware
{
    internal static async Task<(string Summary, string Path)> ScanAsync()
    {
        var cpu = Query("Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors");
        var ram = Query("Win32_ComputerSystem", "TotalPhysicalMemory");
        var gpu = Query("Win32_VideoController", "Name", "DriverVersion", "PNPDeviceID", "ConfigManagerErrorCode");
        var disks = Query("Win32_DiskDrive", "Model", "Size", "InterfaceType");
        var volumes = Query("Win32_LogicalDisk", "DeviceID", "DriveType", "Size", "FreeSpace");
        var thermal = ReadAcpi();
        var nvidia = await ReadNvidiaAsync().ConfigureAwait(false);
        var path = ApoCapture.NewFile("hardware", "json");
        using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, new
        {
            schema = 1, utc = DateTimeOffset.UtcNow, os = Environment.OSVersion.VersionString,
            cpu, ram, gpu, disks, fixed_volumes = volumes.Where(row => Equals(row.GetValueOrDefault("DriveType"), 3u)),
            acpi_zones = thermal, nvidia
        });

        var labels = cpu.Select(row => row.GetValueOrDefault("Name")?.ToString()).Where(value => !string.IsNullOrEmpty(value));
        var adapters = gpu.Select(row => row.GetValueOrDefault("Name")?.ToString()).Where(value => !string.IsNullOrEmpty(value));
        var memory = ram.FirstOrDefault()?.GetValueOrDefault("TotalPhysicalMemory") is ulong bytes
            ? $"{bytes / (double)(1L << 30):F1} GiB de RAM" : "RAM indisponível";
        var summary = $"{string.Join(", ", labels.DefaultIfEmpty("CPU indisponível"))} · {memory}\n" +
            string.Join(", ", adapters.DefaultIfEmpty("GPU indisponível"));
        return (summary, path);
    }

    private static Dictionary<string, object>[] Query(string type, params string[] fields) =>
        QueryScope(@"root\cimv2", type, fields);

    private static Dictionary<string, object>[] QueryScope(string scope, string type, string[] fields)
    {
        var data = new List<Dictionary<string, object>>();
        try
        {
            using var search = new ManagementObjectSearcher(scope,
                "SELECT " + string.Join(", ", fields) + " FROM " + type,
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(4) });
            using var results = search.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                    data.Add(fields.ToDictionary(field => field, field => item[field]));
            }
        }
        catch (Exception error) when (error is ManagementException or UnauthorizedAccessException or COMException)
        {
            Serilog.Log.Debug(error, "APO WMI query unavailable: {Class}", type);
        }
        return data.ToArray();
    }

    private static object ReadAcpi() => QueryScope(@"root\wmi", "MSAcpi_ThermalZoneTemperature",
            ["InstanceName", "CurrentTemperature"])
        .Where(row => row.GetValueOrDefault("CurrentTemperature") is uint value && value > 0)
        .Select(row => new
        {
            zone = row["InstanceName"],
            celsius = Math.Round((uint)row["CurrentTemperature"] / 10.0 - 273.15, 1)
        }).ToArray();

    private static async Task<string> ReadNvidiaAsync()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe")
        };
        var executable = candidates.FirstOrDefault(File.Exists);
        if (executable is null)
            return null;
        try
        {
            using var process = ApoCapture.Start(executable,
                "--query-gpu=name,pci.bus_id,driver_version,memory.total,temperature.gpu," +
                "pcie.link.gen.current,pcie.link.gen.max,pcie.link.width.current,pcie.link.width.max", "--format=csv");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await stderr.ConfigureAwait(false);
                var result = await stdout.ConfigureAwait(false);
                return process.ExitCode == 0 ? result.Trim() : null;
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill();
            }
        }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            Serilog.Log.Debug(error, "APO NVIDIA telemetry unavailable");
            return null;
        }
    }
}
