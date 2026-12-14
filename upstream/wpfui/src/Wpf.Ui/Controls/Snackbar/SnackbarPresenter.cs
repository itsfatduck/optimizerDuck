// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Runtime.ExceptionServices;
using Presentation = (System.Threading.CancellationTokenSource Source, Wpf.Ui.Controls.Snackbar? Visible);

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

public class SnackbarPresenter : System.Windows.Controls.ContentPresenter
{
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(300);
    private Presentation? _operation;
    private CancellationTokenSource? _providedSource;
    private bool _unloaded;

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "WpfAnalyzers.DependencyProperty",
        "WPF0012:CLR property type should match registered type",
        Justification = "seems harmless"
    )]
    public new Snackbar? Content
    {
        // A style or binding can supply other ContentPresenter content between displays.
        get => GetValue(ContentProperty) as Snackbar;
        protected set => SetValue(ContentProperty, value);
    }

    static SnackbarPresenter()
    {
        // ContentPresenter invalidates Content during layout. Keep the active display in
        // effect across invalidations without overwriting a binding on the base property.
        ContentProperty.OverrideMetadata(
            typeof(SnackbarPresenter),
            new FrameworkPropertyMetadata(
                null,
                null,
                static (d, value) => ((SnackbarPresenter)d)._operation?.Visible ?? value
            )
        );
    }

    public SnackbarPresenter()
    {
        Loaded += (_, _) => _unloaded = false;
        Unloaded += (_, _) => OnUnloaded();
    }

    protected Queue<Snackbar> Queue { get; } = new();

    protected CancellationTokenSource CancellationTokenSource
    {
        get => _providedSource ?? (_operation ??= (new CancellationTokenSource(), null)).Source;
        set
        {
            if (_operation?.Source != value && _providedSource != value)
            {
                ResetCancellationTokenSource();
                _providedSource = value;
            }
        }
    }

    protected virtual void OnUnloaded()
    {
        _unloaded = true;
        Queue.Clear();
        ResetCancellationTokenSource();
    }

    protected void ResetCancellationTokenSource()
    {
        _providedSource = null;
        Presentation? current = _operation;
        _operation = null;
        ClearContent();
        if (current is { Visible: not null } active)
        {
            active.Source.Cancel();
        }
        else
        {
            current?.Source.Dispose();
        }
    }

    public virtual void AddToQue(Snackbar snackbar)
    {
        if (_unloaded)
        {
            return;
        }

        Queue.Enqueue(snackbar);
        ShowNext();
    }

    public virtual Task ImmediatelyDisplay(Snackbar snackbar) => PresentAsync(snackbar);

    public virtual Task HideCurrent() => Content is null ? Task.CompletedTask : PresentAsync(null);

    internal async Task ObserveAsync(Task operation)
    {
        try
        {
            await operation;
        }
        catch (Exception ex)
        {
            // The synchronous Show/Hide API reports failures through WPF's normal UI exception path.
            _ = Dispatcher.BeginInvoke(new Action(ExceptionDispatchInfo.Capture(ex).Throw));
        }
    }

    private void ShowNext()
    {
        if (!_unloaded && _operation?.Visible is null && Queue.TryDequeue(out Snackbar? next))
        {
            _ = ObserveAsync(PresentAsync(next));
        }
    }

    private async Task PresentAsync(Snackbar? next)
    {
        if (_unloaded)
        {
            return;
        }

        // Subclasses retain ownership of an injected source. A display owns only its linked token.
        Presentation? previous = _operation;
        using CancellationTokenSource operation = _providedSource is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(_providedSource.Token)
            : previous is { Visible: null } pending
                ? pending.Source
                : new CancellationTokenSource();
        CancellationToken token = operation.Token;
        _providedSource = null;
        Snackbar? current = Content;
        _operation = (operation, current ?? next);
        try
        {
            if (previous is { Visible: not null } active)
            {
                active.Source.Cancel();
            }

            token.ThrowIfCancellationRequested();
            if (current is not null)
            {
                await HideAsync(current, token);
            }

            token.ThrowIfCancellationRequested();
            if (next is null)
            {
                return;
            }

            _operation = (operation, next);
            CoerceValue(ContentProperty);
            token.ThrowIfCancellationRequested();
            next.SetCurrentValue(Snackbar.IsShownProperty, true);
            await Task.Delay(next.Timeout, token);
            token.ThrowIfCancellationRequested();
            await HideAsync(next, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer request or an unload owns the presenter now.
        }
        finally
        {
            if (_operation?.Source == operation)
            {
                _operation = null;
                ClearContent();
                ShowNext();
            }
        }
    }

    private static Task HideAsync(Snackbar snackbar, CancellationToken token)
    {
        snackbar.SetCurrentValue(Snackbar.IsShownProperty, false);
        return Task.Delay(HideDuration, token);
    }

    private void ClearContent()
    {
        if (Content is { } current)
        {
            current.SetCurrentValue(Snackbar.IsShownProperty, false);
            CoerceValue(ContentProperty);
        }
    }
}
