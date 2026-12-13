using CommunityToolkit.Mvvm.ComponentModel;
using optimizerDuck.Common.Extensions;
using Wpf.Ui.Abstractions.Controls;

namespace optimizerDuck.UI.ViewModels;

/// <summary>
///     Provides a base class for view models that support navigation and validation.
/// </summary>
/// <remarks>
///     <see cref="ViewModel"/> implements <see cref="INavigationAware"/> to participate in
///     navigation events. It also inherits from <see cref="ObservableValidator"/> for property
///     change notification and validation support.
///     <para>
///         Override <see cref="InitializeOnceAsync"/> to run one-time setup logic.
///         Override <see cref="OnNavigatedToAsync"/> and <see cref="OnNavigatedFromAsync"/>
///         to react to page transitions.
///     </para>
/// </remarks>
public abstract class ViewModel : LocalizedObject, INavigationAware
{
    private Task? _initialization;

    /// <summary>
    ///     Gets a value that indicates whether the one-time initialization has completed.
    /// </summary>
    /// <value>
    ///     <see langword="true"/> if <see cref="InitializeOnceAsync"/> completed successfully;
    ///     otherwise <see langword="false"/>.
    /// </value>
    protected bool IsInitialized => _initialization?.IsCompletedSuccessfully == true;

    /// <summary>
    ///     Runs one-time initialization logic the first time the page is navigated to.
    /// </summary>
    /// <remarks>
    ///     Override this method to load data or subscribe to events. Successful initialization
    ///     is reused across visits. A later visit may retry a canceled or failed attempt.
    /// </remarks>
    protected virtual Task InitializeOnceAsync() => Task.CompletedTask;

    /// <summary>
    ///     Called when the page becomes the active view.
    /// </summary>
    /// <remarks>
    ///     Visits that overlap share one initialization. A later visit can retry after
    ///     cancellation or failure.
    /// </remarks>
    public virtual async Task OnNavigatedToAsync()
    {
        var initialization = _initialization;
        if (initialization is null or { IsFaulted: true } or { IsCanceled: true })
        {
            // An initializer can raise events before its first await. Publish the shared task first.
            var pending = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            initialization = pending.Task;
            _initialization = initialization;
            try
            {
                await InitializeOnceAsync();
                pending.SetResult();
            }
            catch (OperationCanceledException ex)
            {
                pending.SetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                pending.SetException(ex);
            }
        }

        await initialization;
        OnNavigatedTo();
    }

    /// <summary>
    ///     Called when the page is no longer the active view.
    /// </summary>
    /// <remarks>
    ///     Override this method to clean up resources or stop timers when leaving the page.
    /// </remarks>
    public virtual Task OnNavigatedFromAsync()
    {
        OnNavigatedFrom();

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Called after the page becomes the active view.
    /// </summary>
    /// <remarks>
    ///     Override this method for synchronous logic that runs after every navigation,
    ///     not just the first one.
    /// </remarks>
    public virtual void OnNavigatedTo() { }

    /// <summary>
    ///     Called when the page is no longer the active view.
    /// </summary>
    /// <remarks>
    ///     Override this method for synchronous cleanup logic that runs on every navigation away.
    /// </remarks>
    public virtual void OnNavigatedFrom() { }
}
