using System.Diagnostics;

namespace RootModuleVault.Desktop.Services;

public static class DesktopLauncher
{
    public static void OpenTarget(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch when (OperatingSystem.IsLinux())
        {
            // Fall back to xdg-open when the desktop shell cannot resolve UseShellExecute.
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(target);
            Process.Start(psi);
        }
    }
}
