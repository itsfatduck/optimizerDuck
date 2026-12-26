using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using optimizerDuck.Services.Configuration;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.Windows;

internal partial class LicensesWindow : FluentWindow
{
    private sealed record Document(string Name, string Resource);

    internal LicensesWindow(FrameworkElement source)
    {
        Owner = GetWindow(source);
        SetBinding(
            Motion.IsEnabledProperty,
            new Binding { Source = source, Path = new PropertyPath(Motion.IsEnabledProperty) }
        );
        InitializeComponent();
        Documents.Items.Add(
            new Document(
                Loc.Instance["LegalDialog.Extras.Acknowledgements.Description"],
                "optimizerDuck.THIRD-PARTY-NOTICES.md"
            )
        );
        Documents.Items.Add(new Document("optimizerDuck · GNU GPLv3", "optimizerDuck.LICENSE"));
        Documents.Items.Add(new Document("WPF UI · MIT", "Wpf.Ui.LICENSE.md"));
        Documents.Items.Add(new Document("optimizerDuck Controls", "Wpf.Ui.ThirdPartyNotices.txt"));
        Documents.Items.Add(new Document("CommunityToolkit.Mvvm", "CommunityToolkit.Mvvm.Notices"));
        Documents.Items.Add(new Document("Microsoft.Extensions", "Microsoft.Extensions.Notices"));
        Documents.Items.Add(new Document("System.Management", "System.Management.Notices"));

        const string runtime = "Microsoft.NETCore.App.Notices";
        if (typeof(LicensesWindow).Assembly.GetManifestResourceInfo(runtime) is not null)
            Documents.Items.Add(new Document(".NET Runtime", runtime));

        Documents.SelectedIndex = 0;
    }

    private void ReadDocument(object sender, SelectionChangedEventArgs e)
    {
        if (Documents.SelectedItem is not Document document)
            return;

        using var stream = typeof(LicensesWindow).Assembly.GetManifestResourceStream(
            document.Resource
        ) ?? throw new InvalidOperationException(document.Resource);
        using var reader = new StreamReader(stream);
        DocumentText.Text = reader.ReadToEnd();
        DocumentText.ScrollToHome();
    }
}
