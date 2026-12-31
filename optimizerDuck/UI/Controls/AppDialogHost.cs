using System.Windows.Media.Animation;
using optimizerDuck.UI.Dialogs;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.Controls;

internal sealed class AppDialogHost : ContentDialogHost
{
    protected override void OnContentChanged(object? oldContent, object? newContent)
    {
        BeginAnimation(OpacityProperty, null);
        base.OnContentChanged(oldContent, newContent);

        if (
            oldContent is not null
            || newContent is not ContentDialog { Content: ProcessingDialog }
            || !ReferenceEquals(newContent, Content)
        )
            return;

        // Block input immediately, but avoid flashing the scrim for short operations.
        var reveal = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        reveal.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));
        reveal.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, TimeSpan.FromMilliseconds(150)));
        if (Motion.GetIsEnabled(this))
            reveal.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(233)));

        BeginAnimation(OpacityProperty, reveal);
    }
}
