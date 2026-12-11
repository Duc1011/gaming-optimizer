using System.Runtime.Versioning;
using System.Security.Principal;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Platform;

namespace GameOptimizer.Core.Safety;

/// <summary>
/// Creates a Windows System Restore Point with the built-in Checkpoint-Computer cmdlet
/// (SystemRestore WMI class). Windows throttles restore points to one per 24 h by default, so the
/// documented SystemRestorePointCreationFrequency value is set to 0 for the call and then put back
/// exactly as it was (or deleted if it did not exist).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RestorePointService : IRestorePointService
{
    private readonly ProcessRunner _runner;
    private readonly IRegistryAccess _registry;

    public RestorePointService(ProcessRunner runner, IRegistryAccess registry)
    {
        _runner = runner;
        _registry = registry;
    }

    public (bool Success, string Message) Create(string description)
    {
        // Description is a fixed app string; still strip quotes so it can never break the command.
        var safe = new string(description.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').ToArray());

        var original = RegistrySnapshotHelper.Capture(
            _registry, RegHive.LocalMachine, RegistryPaths.SystemRestore, RegistryPaths.RestorePointCreationFrequency);
        try
        {
            _registry.SetValue(RegHive.LocalMachine, RegistryPaths.SystemRestore, RegistryPaths.RestorePointCreationFrequency, RegValue.DWord(0));

            var r = _runner.Run(
                ProcessRunner.WindowsPowerShell,
                new[]
                {
                    "-NoProfile", "-NonInteractive", "-Command",
                    $"Checkpoint-Computer -Description '{safe}' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop",
                },
                TimeSpan.FromMinutes(5));

            if (r.Success)
            {
                return (true, "Đã tạo điểm khôi phục hệ thống (System Restore Point).");
            }

            var reason = string.IsNullOrWhiteSpace(r.StdErr) ? "không rõ lý do" : r.StdErr.Trim().Split('\n')[0];
            return (false, $"Không tạo được điểm khôi phục (System Protection có thể đang tắt): {reason}");
        }
        catch (Exception ex)
        {
            return (false, $"Không tạo được điểm khôi phục: {ex.Message}");
        }
        finally
        {
            try
            {
                RegistrySnapshotHelper.Restore(_registry, original);
            }
            catch
            {
                // Best effort; the value only throttles restore point frequency.
            }
        }
    }
}

[SupportedOSPlatform("windows")]
public static class AdminGuard
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
