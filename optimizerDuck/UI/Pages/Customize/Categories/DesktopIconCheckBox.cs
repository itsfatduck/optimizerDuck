using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace optimizerDuck.UI.Pages.Customize;

internal sealed class DesktopIconCheckBox : CheckBox
{
    protected override AutomationPeer OnCreateAutomationPeer() => new DesktopIconPeer(this);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus))
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        var requested = e.Key is Key.Add or Key.OemPlus;
        if (IsEnabled && IsChecked != requested)
            OnClick();
    }

    private sealed class DesktopIconPeer(DesktopIconCheckBox owner)
        : CheckBoxAutomationPeer(owner),
            IToggleProvider
    {
        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
                throw new ElementNotEnabledException();

            // WPF's default peer toggles IsChecked without invoking the setting command.
            ((DesktopIconCheckBox)Owner).OnClick();
        }
    }
}
