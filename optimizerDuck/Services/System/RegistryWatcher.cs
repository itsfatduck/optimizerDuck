using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace optimizerDuck.Services.System;

/// <summary>Monitors Windows registry keys for changes using RegNotifyChangeKeyValue.</summary>
public interface IRegistryWatcher : IDisposable
{
    /// <summary>Occurs when a watched registry key or its values change.</summary>
    event EventHandler<string>? RegistryKeyChanged;

    /// <summary>
    ///     Starts watching the specified registry path for changes.
    ///     Multiple paths can be watched simultaneously.
    /// </summary>
    /// <param name="registryPath">
    ///     The full registry path, for example
    ///     "HKCU\Software\Microsoft\Windows\CurrentVersion\Run".
    /// </param>
    void Watch(string registryPath);

    /// <summary>Stops watching the specified registry path.</summary>
    /// <param name="registryPath">The registry path to stop watching.</param>
    void Unwatch(string registryPath);
}

internal sealed partial class RegistryWatcher(ILogger<RegistryWatcher> logger) : IRegistryWatcher
{
    public event EventHandler<string>? RegistryKeyChanged;

    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, PathWatcher> _watchers = new(
        StringComparer.OrdinalIgnoreCase
    );
    private bool _disposed;

    internal RegistryWatcher(ILogger<RegistryWatcher> logger, TimeProvider clock)
        : this(logger) => _clock = clock;

    public void Watch(string registryPath)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (string.IsNullOrWhiteSpace(registryPath) || _watchers.ContainsKey(registryPath))
                return;

            var watcher = new PathWatcher(registryPath, OnPathChanged, logger, _clock);
            _watchers.Add(registryPath, watcher);
            watcher.Start();
        }
    }

    public void Unwatch(string registryPath)
    {
        if (string.IsNullOrWhiteSpace(registryPath))
            return;

        PathWatcher? watcher;
        lock (_lock)
        {
            _watchers.Remove(registryPath, out watcher);
        }
        watcher?.Dispose();
    }

    private void OnPathChanged(PathWatcher watcher)
    {
        EventHandler<string>? handlers;
        lock (_lock)
        {
            if (!_watchers.TryGetValue(watcher.Path, out var current) || current != watcher)
                return;
            handlers = RegistryKeyChanged;
        }
        handlers?.Invoke(this, watcher.Path);
    }

    public void Dispose()
    {
        PathWatcher[] watchers;
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            watchers = [.. _watchers.Values];
            _watchers.Clear();
        }
        foreach (var watcher in watchers)
            watcher.Dispose();
    }

    private sealed class PathWatcher(
        string path,
        Action<PathWatcher> onChanged,
        ILogger logger,
        TimeProvider clock
    ) : IDisposable
    {
        public string Path { get; } = path;

        private readonly CancellationTokenSource _lifetime = new();
        private readonly Lock _lock = new();

        private IntPtr _hKey;
        private AutoResetEvent? _event;
        private RegisteredWaitHandle? _registeredWait;
        private long? _lastDelivery;
        private bool _delivering;
        private bool _changedAgain;
        private bool _disposed;

        public void Start() => _ = ArmWatcherAsync(_lifetime.Token);

        private async Task ArmWatcherAsync(CancellationToken token)
        {
            var attempt = 0;
            while (!token.IsCancellationRequested)
            {
                lock (_lock)
                {
                    if (_disposed)
                        return;

                    try
                    {
                        if (TryArm())
                            break;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(
                            ex,
                            "RegistryWatcher: Failed to watch {Path}, retrying",
                            Path
                        );
                    }

                    CleanupArm();
                }

                var delay = TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(attempt++, 5)));
                await Task.Delay(delay, clock, token).ConfigureAwait(false);
            }

            // A key created while we could not open it may already contain its final values.
            if (attempt > 0 && !token.IsCancellationRequested)
                QueueDelivery(token);
        }

        private bool TryArm()
        {
            var (hive, subKey) = ParseRegistryPath(Path);
            var error = NativeMethods.RegOpenKeyEx(
                hive,
                subKey,
                0,
                NativeMethods.KEY_NOTIFY,
                out var hKey
            );
            if (error != 0 || hKey == IntPtr.Zero)
                return false;

            _hKey = hKey;
            _event = new AutoResetEvent(false);
            var notifyError = NativeMethods.RegNotifyChangeKeyValue(
                _hKey,
                false,
                NativeMethods.REG_NOTIFY_CHANGE_LAST_SET
                    | NativeMethods.REG_NOTIFY_CHANGE_NAME
                    | NativeMethods.REG_NOTIFY_THREAD_AGNOSTIC,
                _event.SafeWaitHandle.DangerousGetHandle(),
                true
            );
            if (notifyError != 0)
                return false;

            _registeredWait = ThreadPool.RegisterWaitForSingleObject(
                _event,
                OnKeyChangedCallback,
                _event,
                Timeout.Infinite,
                true
            );
            return true;
        }

        private void OnKeyChangedCallback(object? state, bool timedOut)
        {
            CancellationToken token;
            lock (_lock)
            {
                if (_disposed || state != _event)
                    return;

                token = _lifetime.Token;
                CleanupArm();
            }

            // A subscriber can write to the same key before returning.
            _ = ArmWatcherAsync(token);
            QueueDelivery(token);
        }

        private void QueueDelivery(CancellationToken token)
        {
            lock (_lock)
            {
                if (_disposed)
                    return;
                if (_delivering)
                {
                    _changedAgain = true;
                    return;
                }

                _delivering = true;
            }

            _ = DeliverAsync(token);
        }

        private async Task DeliverAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                if (_lastDelivery is long last)
                {
                    var delay = TimeSpan.FromMilliseconds(300) - clock.GetElapsedTime(last);
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, clock, token).ConfigureAwait(false);
                }

                lock (_lock)
                {
                    if (_disposed)
                        return;

                    _changedAgain = false;
                    _lastDelivery = clock.GetTimestamp();
                }

                try
                {
                    onChanged(this);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "RegistryWatcher: Could not notify {Path}", Path);
                }

                lock (_lock)
                {
                    if (_changedAgain)
                        continue;

                    _delivering = false;
                    return;
                }
            }
        }

        private void CleanupArm()
        {
            _registeredWait?.Unregister(null);
            _registeredWait = null;
            if (_hKey != IntPtr.Zero)
            {
                NativeMethods.RegCloseKey(_hKey);
                _hKey = IntPtr.Zero;
            }
            _event?.Dispose();
            _event = null;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _lifetime.Cancel();
                _lifetime.Dispose();
                CleanupArm();
            }
        }

        private static (IntPtr hive, string subKey) ParseRegistryPath(string path)
        {
            var firstBackslash = path.IndexOf('\\');
            var root =
                firstBackslash > 0
                    ? path[..firstBackslash].ToUpperInvariant()
                    : path.ToUpperInvariant();

            // Strip trailing colon for compatibility with the RegistryService format, for
            // example "HKLM:", "HKCU:".
            if (root.EndsWith(":"))
                root = root[..^1];

            var subKey = firstBackslash > 0 ? path[(firstBackslash + 1)..] : string.Empty;

            var hive = root switch
            {
                "HKEY_CURRENT_USER" or "HKCU" => NativeMethods.HKEY_CURRENT_USER,
                "HKEY_LOCAL_MACHINE" or "HKLM" => NativeMethods.HKEY_LOCAL_MACHINE,
                "HKEY_CLASSES_ROOT" or "HKCR" => NativeMethods.HKEY_CLASSES_ROOT,
                "HKEY_USERS" or "HKU" => NativeMethods.HKEY_USERS,
                "HKEY_CURRENT_CONFIG" or "HKCC" => NativeMethods.HKEY_CURRENT_CONFIG,
                _ => throw new ArgumentException($"Unknown registry hive: {root}", nameof(path)),
            };

            return (hive, subKey);
        }
    }

    private static partial class NativeMethods
    {
        internal static readonly IntPtr HKEY_CURRENT_USER = new(unchecked((int)0x80000001));
        internal static readonly IntPtr HKEY_LOCAL_MACHINE = new(unchecked((int)0x80000002));
        internal static readonly IntPtr HKEY_CLASSES_ROOT = new(unchecked((int)0x80000000));
        internal static readonly IntPtr HKEY_USERS = new(unchecked((int)0x80000003));
        internal static readonly IntPtr HKEY_CURRENT_CONFIG = new(unchecked((int)0x80000005));

        internal const int KEY_NOTIFY = 0x0010;
        internal const uint REG_NOTIFY_CHANGE_NAME = 0x00000001;
        internal const uint REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
        internal const uint REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;

        [LibraryImport(
            "advapi32.dll",
            EntryPoint = "RegOpenKeyExW",
            SetLastError = true,
            StringMarshalling = StringMarshalling.Utf16
        )]
        internal static partial int RegOpenKeyEx(
            IntPtr hKey,
            string lpSubKey,
            uint ulOptions,
            int samDesired,
            out IntPtr phkResult
        );

        [LibraryImport("advapi32.dll", SetLastError = true)]
        internal static partial int RegNotifyChangeKeyValue(
            IntPtr hKey,
            [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
            uint dwNotifyFilter,
            IntPtr hEvent,
            [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous
        );

        [LibraryImport("advapi32.dll", SetLastError = true)]
        internal static partial int RegCloseKey(IntPtr hKey);
    }
}
