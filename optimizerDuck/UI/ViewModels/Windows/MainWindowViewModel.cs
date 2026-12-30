using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;

namespace optimizerDuck.UI.ViewModels.Windows;

public partial class MainWindowViewModel : LocalizedObject
{
    public string Version => $"[v{Shared.FileVersion}]";

    [RelayCommand]
    private static void OpenSupportLink() => OpenLink(Shared.ContributeURL);

    [RelayCommand]
    private static void OpenDiscordLink() => OpenLink(Shared.DiscordInviteURL);

    private static void OpenLink(string url)
    {
        try
        {
            WindowsShell.Open(url);
        }
        catch (Win32Exception ex)
        {
            Trace.TraceWarning("Could not open {0} (Windows error {1})", url, ex.NativeErrorCode);
        }
    }
}
