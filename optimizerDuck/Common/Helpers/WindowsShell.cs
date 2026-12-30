using System.Diagnostics;

namespace optimizerDuck.Common.Helpers;

internal static class WindowsShell
{
    internal static void Open(string target) =>
        Start(new ProcessStartInfo(target) { UseShellExecute = true });

    internal static void RevealInExplorer(string path, bool useShellExecute = true) =>
        Start(
            new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            {
                UseShellExecute = useShellExecute,
            }
        );

    private static void Start(ProcessStartInfo info) => Process.Start(info)?.Dispose();
}
