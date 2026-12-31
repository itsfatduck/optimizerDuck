using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.ViewModels.Dialogs;
using static optimizerDuck.Test.UI.StaThread;
using Ui = Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.Dialogs;

public sealed class OptimizationDialogTests
{
    [Fact]
    public Task Result_ShowsRetryGuidanceOnlyWhenRetryIsOffered() =>
        RunInStaThreadAsync(async () =>
        {
            const string error = "Access is denied.";
            var dialog = await LoadAsync(
                "OptimizationResultDialog",
                new OptimizationResultDialogViewModel([new Change { Error = error }])
            );
            var hint = Label(dialog, Loc.Instance["OptimizationResultDialog.Description"]);
            Assert.Equal(Visibility.Collapsed, hint.Visibility);
            Assert.Equal(Visibility.Visible, Label(dialog, error).Visibility);

            dialog.PrimaryButtonText = Loc.Instance["Button.Retry"];
            await Dispatcher.Yield(DispatcherPriority.DataBind);
            Assert.Equal(Visibility.Visible, hint.Visibility);

            dialog.IsFooterVisible = false;
            await Dispatcher.Yield(DispatcherPriority.DataBind);
            Assert.Equal(Visibility.Collapsed, hint.Visibility);

            dialog.PrimaryButtonText = string.Empty;
            dialog.IsFooterVisible = true;
            await Dispatcher.Yield(DispatcherPriority.DataBind);
            Assert.Equal(Visibility.Collapsed, hint.Visibility);
        });

    [Theory]
    [InlineData("Access is denied.", FlowDirection.LeftToRight)]
    [InlineData("0000 Sauvegarde système", FlowDirection.LeftToRight)]
    [InlineData("تعذر الوصول إلى الخدمة.", FlowDirection.RightToLeft)]
    public Task Result_InRtl_PreservesErrorTextAndDuration(string error, FlowDirection expected) =>
        RunInStaThreadAsync(async () =>
        {
            var failure = new Change
            {
                Description = "Restore service.",
                Error = error,
                ElapsedMs = 72,
                ErrorDetail = "System.UnauthorizedAccessException: Access is denied.",
            };
            var model = new OptimizationResultDialogViewModel(
                [failure],
                ChangeRecordOperation.Revert
            );
            model.FailedSteps[0].IsErrorDetailExpanded = true;
            var dialog = await LoadAsync("OptimizationResultDialog", model);

            Assert.Equal(expected, Label(dialog, error).FlowDirection);
            Assert.Equal(
                FlowDirection.LeftToRight,
                Label(dialog, failure.Description).FlowDirection
            );
            Assert.Equal(FlowDirection.LeftToRight, Label(dialog, "72 ms").FlowDirection);
            var expander = Assert.Single(Children<Expander>(dialog));
            var toggle = Assert.IsAssignableFrom<UIElement>(
                expander.Template.FindName("HeaderSite", expander)
            );
            var peer = UIElementAutomationPeer.CreatePeerForElement(toggle);
            Assert.Equal(Loc.Instance["OptimizationResultDialog.Details"], peer.GetName());

            var details = Assert.Single(Children<TextBox>(dialog));
            Assert.True(details.IsReadOnly);
            Assert.Equal(failure.ErrorDetail, details.Text);
            Assert.Equal(FlowDirection.LeftToRight, details.FlowDirection);
        });

    [Fact]
    public Task Details_HistoryPreservesDurationAndNamesEachAction() =>
        RunInStaThreadAsync(async () =>
        {
            const string error = "Failed.";
            var source = OptimizationSource.From("Service reference", "https://example.org/");
            var command = new RelayCommand(() => Assert.Fail());
            var step = new ChangeRecordStepViewModel(
                new ChangeRecordStep
                {
                    Ok = false,
                    Error = error,
                    ElapsedMs = 1200,
                }
            );
            var dialog = await LoadAsync(
                "OptimizationDetailsDialog",
                new
                {
                    Sources = new[] { source },
                    Steps = new[] { step },
                    HasRecord = true,
                    ShowRevertFileAction = true,
                    OpenSourceUrlCommand = command,
                    ViewSourceOnGitHubCommand = command,
                    OpenRecordFileCommand = command,
                    OpenRevertFileCommand = command,
                }
            );
            Assert.Equal(FlowDirection.LeftToRight, Label(dialog, "1.2 s").FlowDirection);
            Assert.Equal(FlowDirection.LeftToRight, Label(dialog, error).FlowDirection);
            var names = Children<Ui.CardAction>(dialog)
                .Select(card => UIElementAutomationPeer.CreatePeerForElement(card).GetName());
            Assert.Equal(
                [
                    source.Title,
                    Loc.Instance["OptimizationDetailsDialog.Other.ViewSource.Title"],
                    Loc.Instance["OptimizationDetailsDialog.Other.OpenRecordFile.Title"],
                    Loc.Instance["OptimizationDetailsDialog.Other.OpenRevertFile.Title"],
                ],
                names
            );
        });

    [Fact]
    public Task Options_InteractiveTradeOffUsesDescriptionContrast() =>
        RunInStaThreadAsync(async () =>
        {
            const string key =
                "Optimizer.BloatwareAndServices.DisableOptionalFeatureServices"
                + ".Option.DisableBluetooth";
            var option = new OptimizationOption
            {
                Key = "DisableBluetooth",
                Kind = OptimizationOptionKind.Toggle,
                LabelKey = key + ".Label",
                DescriptionKey = key + ".Description",
                TradeOffKey = key + ".TradeOff",
                DefaultValue = "false",
            };
            var item = new OptimizationOptionItemViewModel(option, false, () => Assert.Fail());
            var dialog = await LoadAsync(
                "OptimizationOptionsDialog",
                new { Options = new[] { item } }
            );
            var tradeOff = Label(dialog, item.TradeOff);
            Assert.Same(Label(dialog, item.Description).Foreground, tradeOff.Foreground);
            Assert.Same(dialog.FindResource("TextFillColorSecondaryBrush"), tradeOff.Foreground);
        });

    private static async Task<Ui.ContentDialog> LoadAsync(string name, object model)
    {
        var view = AppXaml.Load($"UI/Dialogs/{name}.xaml");
        var ns = view.Name.Namespace;
        var ui = view.GetNamespaceOfPrefix("ui")!;
        view.Attributes().Where(a => !a.IsNamespaceDeclaration).Remove();
        foreach (var attr in view.Attributes())
            if (attr.Value.StartsWith("clr-namespace:", StringComparison.Ordinal))
                attr.Value += ";assembly=optimizerDuck";
        view.Descendants()
            .Attributes("KeyDown")
            .Where(a => a.Value == "PreventRetryFromErrorDetail")
            .Remove();
        if (name == "OptimizationDetailsDialog")
        {
            var body = view.Element(ns + "StackPanel")!;
            body.ReplaceNodes(
                body.Descendants(ns + "ItemsControl")
                    .Where(item =>
                        (string?)item.Attribute("ItemsSource")
                            is "{Binding Sources}"
                                or "{Binding Steps}"
                    ),
                body.Elements(ui + "CardAction")
            );
        }
        if (name == "OptimizationOptionsDialog")
            view.ReplaceNodes(view.Descendants(ns + "ItemsControl").First());

        var host = new XElement(ns + "Border", new XElement(ui + "ContentDialog", view));
        AppXaml.AddResources(host, "ui:ContentDialog", "ui:ToggleSwitch", "TransparentButtonStyle");
        var root = (Border)XamlReader.Parse(host.ToString());
        Ui.Motion.SetIsEnabled(root, false);
        root.DataContext = model;
        root.FlowDirection = FlowDirection.RightToLeft;
        var dialog = Assert.IsType<Ui.ContentDialog>(root.Child);
        dialog.CloseButtonText = Loc.Instance["Button.Ok"];
        root.Measure(new Size(900, 700));
        root.Arrange(new Rect(0, 0, 900, 700));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
        return dialog;
    }

    private static TextBlock Label(DependencyObject parent, string text) =>
        Children<TextBlock>(parent).First(block => block.Text == text);

    private static IEnumerable<T> Children<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
                yield return match;
            foreach (var descendant in Children<T>(child))
                yield return descendant;
        }
    }
}
