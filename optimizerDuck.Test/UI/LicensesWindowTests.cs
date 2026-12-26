using System.IO;
using System.Windows.Controls;
using optimizerDuck.UI.Windows;
using Wpf.Ui.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class LicensesWindowTests
{
    [Fact]
    public Task Viewer_TracksMotionChangesOnTheOpeningPage() =>
        RunInStaThreadAsync(() =>
        {
            var source = new Grid();
            Motion.SetIsEnabled(source, false);
            var window = new LicensesWindow(source);
            try
            {
                Assert.False(Motion.GetIsEnabled(window.Documents));
                Motion.SetIsEnabled(source, true);
                Assert.True(Motion.GetIsEnabled(window.Documents));
                return Task.CompletedTask;
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Acknowledgements_OpensEveryBundledNoticeWithoutLeavingTheApp() =>
        RunInStaThreadAsync(() =>
        {
            var window = new LicensesWindow(new Grid());
            try
            {
                Assert.True(window.DocumentText.IsReadOnly);
                Assert.Contains("WPF UI Contributors", window.DocumentText.Text);

                var displayed = new HashSet<string>();
                for (int i = 0; i < window.Documents.Items.Count; i++)
                {
                    window.Documents.SelectedIndex = i;
                    Assert.False(string.IsNullOrWhiteSpace(window.DocumentText.Text));
                    displayed.Add(window.DocumentText.Text.ReplaceLineEndings());
                }

                var assembly = typeof(LicensesWindow).Assembly;
                string[] required =
                [
                    "optimizerDuck.LICENSE",
                    "optimizerDuck.THIRD-PARTY-NOTICES.md",
                    "Wpf.Ui.LICENSE.md",
                    "Wpf.Ui.ThirdPartyNotices.txt",
                    "CommunityToolkit.Mvvm.Notices",
                    "Microsoft.Extensions.Notices",
                    "System.Management.Notices",
                ];
                foreach (string name in required)
                {
                    using var stream = assembly.GetManifestResourceStream(name);
                    Assert.NotNull(stream);
                    using var reader = new StreamReader(stream);
                    Assert.Contains(reader.ReadToEnd().ReplaceLineEndings(), displayed);
                }

                return Task.CompletedTask;
            }
            finally
            {
                window.Close();
            }
        });
}
