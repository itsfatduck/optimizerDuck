using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using optimizerDuck.Common.Converters;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI;

public sealed class NumberBoxBindingTests
{
    [Theory]
    [InlineData(1000, "1", 1000)]
    [InlineData(1800, "1", 1000)]
    [InlineData(1000, "1500", 1500)]
    [InlineData(1800, "NaN", 1800)]
    [InlineData(1800, "1e999", 1800)]
    [InlineData(1800, "2147483647", int.MaxValue)]
    [InlineData(1800, "2147483648", 1800, 2147483648d)]
    public Task ShellTimeout_OnlyWritesTheCommittedIntegerOnFocusLoss(
        int initial,
        string input,
        int expected,
        double? rejectedValue = null
    ) =>
        StaThread
            .RunInStaThreadAsync(async () =>
            {
                var settings = new Settings(initial);
                // Mirror the SettingsPage binding without starting its configuration writer.
                var box = new NumberBox { Minimum = 1000, SmallChange = 1000 };
                box.SetBinding(
                    NumberBox.ValueProperty,
                    new Binding(nameof(Settings.ShellTimeoutMs))
                    {
                        Source = settings,
                        Mode = BindingMode.TwoWay,
                        UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
                        Converter = new ObjectToNullableDoubleConverter(),
                        ConverterParameter = "Int",
                    }
                );
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                // A routed LostFocus event alone skips NumberBox.OnLostFocus.
                var scope = new Grid { Children = { box } };
                FocusManager.SetIsFocusScope(scope, true);
                FocusManager.SetFocusedElement(scope, box);
                Assert.True(box.IsFocused);
                box.Text = input;
                Assert.Equal(initial, box.Value);
                Assert.Empty(settings.Writes);

                FocusManager.SetFocusedElement(scope, null);
                Assert.Equal(rejectedValue.HasValue, Validation.GetHasError(box));
                Assert.Equal(rejectedValue.HasValue ? input : expected.ToString(), box.Text);
                Assert.Equal(rejectedValue ?? expected, box.Value);
                Assert.Equal(expected, settings.ShellTimeoutMs);
                int[] expectedWrites = initial == expected ? [] : [expected];
                Assert.Equal(expectedWrites, settings.Writes);

                FocusManager.SetFocusedElement(scope, box);
                box.Text = "2000";
                FocusManager.SetFocusedElement(scope, null);
                Assert.False(Validation.GetHasError(box));
                Assert.Equal(2000, settings.ShellTimeoutMs);
                Assert.Equal([.. expectedWrites, 2000], settings.Writes);
                Assert.True(BindingOperations.IsDataBound(box, NumberBox.ValueProperty));
            })
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private sealed class Settings(int initial)
    {
        public List<int> Writes { get; } = [];

        public int ShellTimeoutMs
        {
            get;
            set
            {
                Writes.Add(value);
                field = value;
            }
        } = initial;
    }
}
