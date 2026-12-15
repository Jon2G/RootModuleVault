using System.Diagnostics;
using System.Text;

namespace RootModuleVault.Core.Adb;

public sealed class AdbClient
{
    private readonly string _adbPath;
    private readonly AdbCommandLog _log;

    public AdbClient(string adbPath, AdbCommandLog? log = null)
    {
        _adbPath = adbPath;
        _log = log ?? new AdbCommandLog();
    }

    public AdbCommandLog Log => _log;
    public string AdbPath => _adbPath;

    public static AdbClient CreateDefault(AdbCommandLog? log = null)
    {
        var path = AdbDiscovery.FindAdbPath()
            ?? throw new InvalidOperationException("adb not found. Install platform-tools or add adb to PATH.");
        return new AdbClient(path, log);
    }

    public Task<AdbResult> GetVersionAsync(CancellationToken ct = default)
        => RunAsync(["version"], serial: null, ct);

    public async Task<IReadOnlyList<(string Serial, string State)>> ListDevicesAsync(CancellationToken ct = default)
    {
        var result = await RunAsync(["devices"], serial: null, ct).ConfigureAwait(false);
        var list = new List<(string, string)>();
        foreach (var line in result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2)
                list.Add((parts[0], parts[1]));
        }
        return list;
    }

    public Task<AdbResult> ShellAsync(string serial, string command, CancellationToken ct = default)
        => RunAsync(["-s", serial, "shell", command], serial, ct);

    public Task<AdbResult> RootShellAsync(string serial, string command, CancellationToken ct = default)
    {
        // Prefer already-root adbd; fall back to su -c.
        var escaped = command.Replace("\"", "\\\"");
        return RunAsync(["-s", serial, "shell", $"su -c \"{escaped}\""], serial, ct);
    }

    public async Task<AdbResult> ShellPreferRootAsync(string serial, string command, CancellationToken ct = default)
    {
        var id = await ShellAsync(serial, "id", ct).ConfigureAwait(false);
        if (id.Stdout.Contains("uid=0", StringComparison.Ordinal))
            return await ShellAsync(serial, command, ct).ConfigureAwait(false);
        return await RootShellAsync(serial, command, ct).ConfigureAwait(false);
    }

    public Task<AdbResult> PushAsync(string serial, string localPath, string remotePath, CancellationToken ct = default)
        => RunAsync(["-s", serial, "push", localPath, remotePath], serial, ct);

    public Task<AdbResult> PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => RunAsync(["-s", serial, "pull", remotePath, localPath], serial, ct);

    public Task<AdbResult> RebootAsync(string serial, CancellationToken ct = default)
        => RunAsync(["-s", serial, "reboot"], serial, ct);

    public async Task WaitForDeviceAsync(string serial, TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var devices = await ListDevicesAsync(ct).ConfigureAwait(false);
            if (devices.Any(d => d.Serial == serial && d.State == "device"))
            {
                // give shell a moment after boot
                await Task.Delay(2000, ct).ConfigureAwait(false);
                return;
            }
            await Task.Delay(2000, ct).ConfigureAwait(false);
        }
        throw new TimeoutException($"Device {serial} did not return within {timeout}.");
    }

    public async Task<string?> GetPropAsync(string serial, string prop, CancellationToken ct = default)
    {
        var result = await ShellAsync(serial, $"getprop {prop}", ct).ConfigureAwait(false);
        var value = result.Stdout.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private async Task<AdbResult> RunAsync(IReadOnlyList<string> args, string? serial, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _adbPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        var display = $"{_adbPath} {string.Join(' ', args)}";
        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        _log.Append(display, stdout, stderr, process.ExitCode);
        return new AdbResult(process.ExitCode, stdout, stderr, serial);
    }
}

public readonly record struct AdbResult(int ExitCode, string Stdout, string Stderr, string? Serial)
{
    public bool Success => ExitCode == 0;
}
