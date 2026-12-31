using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Optimizations.Models.StartupManager;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;
using StartupApp = optimizerDuck.Domain.Optimizations.Models.StartupManager.StartupApp;
using StartupTask = optimizerDuck.Domain.Optimizations.Models.StartupManager.StartupTask;

namespace optimizerDuck.Services.UI;

internal readonly record struct StartupScan<T>(List<T> Items, bool Succeeded = true);

public partial class StartupManagerService(ILogger<StartupManagerService> logger)
{
    private static readonly ConcurrentDictionary<string, BitmapSource?> IconCache = new(
        StringComparer.OrdinalIgnoreCase
    );

    private const string ApprovedRoot =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    /// <summary>
    ///     Retrieves all startup applications from registry Run/RunOnce keys (including the 32-bit
    ///     Wow6432Node view), startup folders, and packaged (UWP / MSIX) apps with StartupTask
    ///     declarations, including their enabled state and icons.
    /// </summary>
    /// <returns>A list of <see cref="StartupApp"/> instances sorted by name.</returns>
    public async Task<List<StartupApp>> GetStartupAppsAsync() =>
        (await ScanStartupAppsAsync().ConfigureAwait(false)).Items;

    internal async Task<StartupScan<StartupApp>> ScanStartupAppsAsync()
    {
        var apps = new List<StartupApp>();
        var complete = true;

        await Task.Run(() =>
        {
            complete &= ScanRegistryKey(
                RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupAppLocation.RegistryHKCURun,
                apps
            );
            complete &= ScanRegistryKey(
                RegistryHive.LocalMachine,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupAppLocation.RegistryHKLMRun,
                apps
            );
            complete &= ScanRegistryKey(
                RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupAppLocation.RegistryHKCURunOnce,
                apps
            );
            complete &= ScanRegistryKey(
                RegistryHive.LocalMachine,
                @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupAppLocation.RegistryHKLMRunOnce,
                apps
            );

            complete &= ScanRegistryKey(
                RegistryHive.LocalMachine,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupAppLocation.RegistryHKLMRun32,
                apps
            );
            complete &= ScanRegistryKey(
                RegistryHive.LocalMachine,
                @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupAppLocation.RegistryHKLMRunOnce32,
                apps
            );

            complete &= ScanDirectory(
                Environment.SpecialFolder.Startup,
                StartupAppLocation.UserStartupFolder,
                apps
            );
            complete &= ScanDirectory(
                Environment.SpecialFolder.CommonStartup,
                StartupAppLocation.CommonStartupFolder,
                apps
            );

            var packaged = ScanUwpStartupTasks();
            complete &= packaged.Succeeded;
            apps.AddRange(packaged.Items.Select(e => e.App));

            Parallel.ForEach(
                apps,
                new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                app =>
                {
                    var enabled = ReadAppState(app);
                    app.IsStateKnown = enabled.HasValue;
                    app.IsEnabled = enabled.GetValueOrDefault();
                    var appInfo = GetAppInfo(app.Command);
                    var publisher = !string.IsNullOrWhiteSpace(appInfo.Publisher)
                        ? appInfo.Publisher
                        : appInfo.Description;
                    if (string.IsNullOrWhiteSpace(publisher))
                        publisher = app.Location switch
                        {
                            StartupAppLocation.UserStartupFolder
                            or StartupAppLocation.CommonStartupFolder => "Folder Shortcut",
                            StartupAppLocation.UwpStartupTask => app.Publisher, // preset from package identity
                            _ => "Registry",
                        };

                    app.Publisher = publisher;
                    app.FilePath ??= appInfo.FilePath;
                    app.LogoImage ??= ExtractIcon(app.Command);
                }
            );

            // Fill remaining packaged-app icons from the package logo PNG (apps without a
            // win32 exe)
            Parallel.ForEach(
                packaged.Items.Where(e => e.App.LogoImage == null && e.LogoPath != null),
                new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                e => e.App.LogoImage = LoadFrozenBitmapImage(e.LogoPath!)
            );
        });

        logger.LogInformation("Retrieved {Count} startup apps", apps.Count);

        return new(apps.OrderBy(a => a.Name).ToList(), complete && apps.All(a => a.IsStateKnown));
    }

    private bool ScanRegistryKey(
        RegistryHive hive,
        string subKeyPath,
        StartupAppLocation location,
        List<StartupApp> apps
    )
    {
        try
        {
            var view = Uses32BitRunView(location) ? RegistryView.Registry32 : RegistryView.Default;
            using var rootKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = rootKey.OpenSubKey(subKeyPath);
            if (key == null)
                return true;

            var complete = true;
            foreach (var valueName in key.GetValueNames())
            {
                if (key.GetValue(valueName) is not { } command)
                {
                    complete = false;
                    continue;
                }

                apps.Add(
                    new StartupApp
                    {
                        Name = valueName,
                        Command = command.ToString() ?? string.Empty,
                        Location = location,
                        PathOrKey = $@"{rootKey.Name}\{subKeyPath}",
                        OriginalValueNameOrFileName = valueName,
                    }
                );
            }
            return complete;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to scan registry startup: {Path}", subKeyPath);
            return false;
        }
    }

    private static bool Uses32BitRunView(StartupAppLocation location) =>
        location
            is StartupAppLocation.RegistryHKLMRun32
                or StartupAppLocation.RegistryHKLMRunOnce32;

    private static string GetApprovedSubKeyPath(StartupAppLocation location) =>
        ApprovedRoot
        + @"\"
        + (
            location switch
            {
                StartupAppLocation.RegistryHKLMRun32 => "Run32",
                StartupAppLocation.RegistryHKLMRunOnce32 => "RunOnce32",
                StartupAppLocation.RegistryHKCURunOnce or StartupAppLocation.RegistryHKLMRunOnce =>
                    "RunOnce",
                StartupAppLocation.UserStartupFolder or StartupAppLocation.CommonStartupFolder =>
                    "StartupFolder",
                _ => "Run",
            }
        );

    private bool ScanDirectory(
        Environment.SpecialFolder folder,
        StartupAppLocation location,
        List<StartupApp> apps
    )
    {
        try
        {
            var dirPath = Environment.GetFolderPath(
                folder,
                Environment.SpecialFolderOption.DoNotVerify
            );
            if (string.IsNullOrWhiteSpace(dirPath))
                return false;

            foreach (var file in Directory.EnumerateFiles(dirPath))
            {
                var fileName = Path.GetFileName(file);

                // Hide pure .ini files like desktop.ini
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = Path.GetFileNameWithoutExtension(fileName);

                apps.Add(
                    new StartupApp
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? fileName : name,
                        Command = file,
                        Location = location,
                        PathOrKey = dirPath,
                        OriginalValueNameOrFileName = fileName,
                    }
                );
            }
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to scan directory: {Dir}", folder);
            return false;
        }
    }

    private sealed record UwpStartupEntry(StartupApp App, string? LogoPath);

    private const string SystemAppDataRoot =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    /// <summary>
    ///     The per-user repository of installed packages. Its subkey names are package full names and
    ///     <c>PackageRootFolder</c> is the install location, which is what the manifest scan needs.
    ///     Reading it here keeps the publish free of the Windows SDK projection that
    ///     <c>PackageManager</c> drags in.
    /// </summary>
    private const string PackageRepositoryRoot =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    /// <summary>
    ///     Enumerates packaged (UWP / MSIX) apps that declare a StartupTask in their manifest. The
    ///     enable state comes from
    ///     <c>HKCU\...\AppModel\SystemAppData\{FamilyName}\{TaskId}\State</c>
    ///     (0=Disabled, 1=DisabledByUser, 2=Enabled, 4=EnabledByPolicy); when no state exists yet,
    ///     the manifest's Enabled attribute decides.
    /// </summary>
    private StartupScan<UwpStartupEntry> ScanUwpStartupTasks()
    {
        var entries = new List<UwpStartupEntry>();
        var complete = true;

        try
        {
            using var repository = Registry.CurrentUser.OpenSubKey(PackageRepositoryRoot);
            if (repository == null)
                return new(entries);

            var packageSpecs =
                new List<(
                    string PackageKeyName,
                    string InstallPath,
                    string PackageId,
                    string? DisplayName
                )>();

            foreach (var packageKeyName in repository.GetSubKeyNames())
            {
                try
                {
                    using var packageKey = repository.OpenSubKey(packageKeyName);
                    if (packageKey == null)
                    {
                        complete = false;
                        continue;
                    }
                    if (packageKey.GetValue("PackageRootFolder") is not string installPath)
                        continue;

                    packageSpecs.Add(
                        (
                            packageKeyName,
                            installPath,
                            packageKey.GetValue("PackageID") as string ?? packageKeyName,
                            packageKey.GetValue("DisplayName") as string
                        )
                    );
                }
                catch (Exception ex)
                {
                    complete = false;
                    logger.LogWarning(ex, "Failed to inspect package {Package}", packageKeyName);
                }
            }

            var failed = new bool[packageSpecs.Count];
            var slotEntries = new List<UwpStartupEntry>?[packageSpecs.Count];
            Parallel.For(
                0,
                packageSpecs.Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8),
                },
                i =>
                {
                    var spec = packageSpecs[i];
                    try
                    {
                        var manifestText = ReadPackageManifest(
                            spec.InstallPath,
                            spec.PackageKeyName,
                            GetPackagePath
                        );
                        if (
                            manifestText == null
                            || !manifestText.Contains("StartupTask", StringComparison.Ordinal)
                        )
                            return;

                        var manifest = XDocument.Parse(manifestText);
                        var startupTasks = manifest
                            .Descendants()
                            .Where(e => e.Name.LocalName == "StartupTask")
                            .ToList();
                        if (startupTasks.Count == 0)
                            return;

                        var familyName = PackageFamilyName(spec.PackageId);
                        if (familyName == null)
                        {
                            failed[i] = true;
                            return;
                        }

                        var identity = manifest
                            .Descendants()
                            .FirstOrDefault(e => e.Name.LocalName == "Identity");
                        var displayName = ResolvePackageName(manifest, identity, spec.DisplayName);
                        var publisher = ResolvePublisher(identity);
                        var logoPath = ResolvePackageLogoPath(manifest, spec.InstallPath);

                        var localEntries = new List<UwpStartupEntry>(startupTasks.Count);
                        foreach (var task in startupTasks)
                        {
                            var taskId = (string?)task.Attribute("TaskId");
                            if (string.IsNullOrWhiteSpace(taskId))
                            {
                                failed[i] = true;
                                continue;
                            }

                            // The application that declares the task is the one the shell names, and its
                            // executable is the one this entry opens.
                            var application = task.Ancestors()
                                .FirstOrDefault(e => e.Name.LocalName == "Application");
                            var name = ResolveAppName(
                                familyName,
                                (string?)application?.Attribute("Id")
                            ) ?? displayName;

                            var manifestEnabled = string.Equals(
                                (string?)task.Attribute("Enabled"),
                                "true",
                                StringComparison.OrdinalIgnoreCase
                            );

                            var exePath = ResolvePackageExecutable(
                                manifest,
                                application,
                                spec.InstallPath
                            );

                            localEntries.Add(
                                new UwpStartupEntry(
                                    new StartupApp
                                    {
                                        Name = startupTasks.Count > 1 ? $"{name} ({taskId})" : name,
                                        Command = exePath ?? familyName,
                                        Location = StartupAppLocation.UwpStartupTask,
                                        PathOrKey =
                                            $@"{Registry.CurrentUser.Name}\{SystemAppDataRoot}\{familyName}",
                                        OriginalValueNameOrFileName = taskId,
                                        ManifestEnabled = manifestEnabled,
                                        Publisher = publisher,
                                        FilePath =
                                            exePath != null && File.Exists(exePath)
                                                ? exePath
                                                : null,
                                    },
                                    logoPath
                                )
                            );
                        }

                        if (localEntries.Count > 0)
                            slotEntries[i] = localEntries;
                    }
                    catch (Exception ex)
                    {
                        failed[i] = true;
                        logger.LogWarning(
                            ex,
                            "Failed to scan startup task of package {Package}",
                            spec.PackageKeyName
                        );
                    }
                }
            );

            complete &= !failed.Contains(true);
            foreach (var slot in slotEntries)
            {
                if (slot != null)
                    entries.AddRange(slot);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to scan packaged app startup tasks");
            complete = false;
        }

        return new(entries, complete);
    }

    internal static string? ReadPackageManifest(
        string installPath,
        string packageFullName,
        Func<string, string?> resolvePath
    )
    {
        const string manifest = "AppxManifest.xml";
        try
        {
            return File.ReadAllText(Path.Combine(installPath, manifest));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Sparse packages can keep their manifest separate from the executable.
            var path = resolvePath(packageFullName);
            return path == null ? null : File.ReadAllText(Path.Combine(path, manifest));
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetPackagePathByFullName(
        string packageFullName,
        ref uint length,
        Span<char> path
    );

    private static string? GetPackagePath(string packageFullName)
    {
        const int insufficientBuffer = 122;
        const int notFound = 1168;
        uint length = 0;
        var error = GetPackagePathByFullName(packageFullName, ref length, default);
        if (error == insufficientBuffer)
        {
            var buffer = new char[length];
            error = GetPackagePathByFullName(packageFullName, ref length, buffer);
            if (error == 0)
                return new string(buffer, 0, (int)length - 1);
        }

        return error == notFound ? null : throw new Win32Exception(error);
    }

    /// <summary>
    ///     Reads the package family name out of a package full name
    ///     (<c>Name_Version_Architecture_ResourceId_PublisherId</c>). A package name cannot carry an
    ///     underscore, so the first and last segment are the ones a family name is made of.
    /// </summary>
    /// <param name="packageFullName">The package full name.</param>
    /// <returns>The family name, or <see langword="null" /> when the name is not parseable.</returns>
    internal static string? PackageFamilyName(string packageFullName)
    {
        var segments = packageFullName.Split('_');
        if (segments.Length < 2)
            return null;

        var name = segments[0];
        var publisherId = segments[^1];
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisherId))
            return null;

        return $"{name}_{publisherId}";
    }

    /// <summary>Resolves the name a package declares, falling back to its identity name.</summary>
    private static string ResolvePackageName(
        XDocument manifest,
        XElement? identity,
        string? repositoryDisplayName
    )
    {
        var properties = manifest
            .Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Properties");
        var declaredName = (string?)
            properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName");

        var name = ReadDisplayName(declaredName) ?? ReadDisplayName(repositoryDisplayName);
        if (name != null)
            return name;

        return (string?)identity?.Attribute("Name") ?? string.Empty;
    }

    /// <summary>
    ///     Turns a manifest or repository display name into text, or <see langword="null" /> when it
    ///     names a resource this process cannot resolve.
    /// </summary>
    internal static string? ReadDisplayName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var resolved = value.StartsWith('@') ? IndirectString.Resolve(value) : value;
        resolved = resolved?.Trim();

        return
            string.IsNullOrWhiteSpace(resolved)
            || resolved.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
            ? null
            : resolved;
    }

    /// <summary>
    ///     Reads the name the shell shows for a packaged app, which is the localized one: the shell
    ///     resolves the resource names a manifest leaves as <c>ms-resource:</c>.
    /// </summary>
    private static string? ResolveAppName(string familyName, string? applicationId)
    {
        if (string.IsNullOrWhiteSpace(applicationId))
            return null;

        try
        {
            var name = ShellDisplayName
                .Read($@"shell:AppsFolder\{familyName}!{applicationId}")
                ?.Trim();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            // The shell does not know this app, so the package name is the best name there is.
            return null;
        }
    }

    private static string ResolvePublisher(XElement? identity)
    {
        var publisher = (string?)identity?.Attribute("Publisher") ?? string.Empty;
        return publisher.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)
            ? publisher[3..]
            : publisher;
    }

    private static string? ResolvePackageExecutable(
        XDocument manifest,
        XElement? application,
        string installPath
    )
    {
        var exe = (string?)application?.Attribute("Executable")
            ?? manifest
                .Descendants()
                .Where(e => e.Name.LocalName == "Application")
                .Select(e => (string?)e.Attribute("Executable"))
                .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
        if (string.IsNullOrWhiteSpace(exe))
            return null;

        return Path.IsPathRooted(exe) ? exe : Path.Combine(installPath, exe);
    }

    /// <summary>Resolves the logo a manifest declares against the package's install location.</summary>
    private static string? ResolvePackageLogoPath(XDocument manifest, string installPath)
    {
        var properties = manifest
            .Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Properties");
        var declared = (string?)
            properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")
            ?? manifest
                .Descendants()
                .Where(e => e.Name.LocalName is "VisualElements" or "DefaultTile")
                .Select(e =>
                    (string?)e.Attribute("Square44x44Logo") ?? (string?)e.Attribute("Logo")
                )
                .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

        return ResolveManifestPath(declared, installPath);
    }

    private static string? ResolveManifestPath(string? declared, string installPath)
    {
        if (string.IsNullOrWhiteSpace(declared))
            return null;

        try
        {
            var path = declared;
            if (
                Uri.TryCreate(declared, UriKind.Absolute, out var uri)
                && uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase)
            )
                path = uri.AbsolutePath.TrimStart('/');
            else if (Uri.TryCreate(declared, UriKind.Absolute, out uri) && uri.IsFile)
                path = uri.LocalPath;

            path = Path.IsPathRooted(path)
                ? path
                : Path.Combine(installPath, path.Replace('/', '\\'));

            if (File.Exists(path))
                return path;

            // The logo may be declared without a scale qualifier; probe the usual variants
            var dir = Path.GetDirectoryName(path);
            if (dir == null)
                return null;
            var baseName = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            foreach (
                var suffix in new[]
                {
                    ".scale-200",
                    ".scale-150",
                    ".scale-125",
                    ".scale-100",
                    ".targetsize-48",
                    ".targetsize-36",
                }
            )
            {
                var candidate = Path.Combine(dir, baseName + suffix + ext);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch
        {
            // ignored, no logo for this package
        }

        return null;
    }

    /// <summary>Resolves an indirect string (<c>@...</c>) through the shell's own resolver.</summary>
    private static partial class IndirectString
    {
        [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
        private static unsafe partial int SHLoadIndirectString(
            string source,
            char* outBuffer,
            uint outBufferCount,
            IntPtr reserved
        );

        internal static unsafe string? Resolve(string source)
        {
            Span<char> buffer = stackalloc char[1024];
            fixed (char* ptr = buffer)
            {
                if (SHLoadIndirectString(source, ptr, (uint)buffer.Length, IntPtr.Zero) != 0)
                    return null;
            }

            var nullIndex = buffer.IndexOf('\0');
            return new string(nullIndex >= 0 ? buffer[..nullIndex] : buffer);
        }
    }

    /// <summary>Reads the display name the shell gives a shell namespace item.</summary>
    private static class ShellDisplayName
    {
        private const uint NormalDisplay = 0;

        private static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

        internal static string? Read(string parsingName)
        {
            IShellItem? item = null;
            try
            {
                SHCreateItemFromParsingName(parsingName, IntPtr.Zero, in ShellItemId, out item);
                item.GetDisplayName(NormalDisplay, out var name);
                try
                {
                    return Marshal.PtrToStringUni(name);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(name);
                }
            }
            finally
            {
                if (item != null)
                    Marshal.ReleaseComObject(item);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(
            string path,
            IntPtr bindContext,
            in Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem item
        );

        [ComImport]
        [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(
                IntPtr bindContext,
                ref Guid handler,
                ref Guid iid,
                out IntPtr result
            );

            void GetParent(out IShellItem parent);

            void GetDisplayName(uint format, out IntPtr name);

            void GetAttributes(uint mask, out uint attributes);

            void Compare(IShellItem other, uint hint, out int order);
        }
    }

    internal static BitmapImage? LoadFrozenBitmapImage(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 72;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            // ignored, fall back to no icon
        }

        return null;
    }

    /// <summary>
    ///     Enables or disables a startup application through the registry provider.
    /// </summary>
    /// <param name="call">The operation that records the result.</param>
    /// <param name="app">The startup app to toggle.</param>
    /// <param name="enable">
    ///     <see langword="true"/> to enable, <see langword="false"/> to disable.
    /// </param>
    /// <returns>The toggle outcome.</returns>
    public Task<OpResult> ToggleStartupApp(OpCall call, StartupApp app, bool enable) =>
        Task.Run(
            () =>
            {
                var target = GetAppStateTarget(app);
                if (target is null)
                {
                    var error = ServiceStrings.Format(
                        ServiceStrings.StartupAppErrorUnsupportedLocation,
                        app.Name
                    );
                    return RecordAppFailure(call, app.Name, enable, error);
                }

                return SetAppState(call, target.Value, app.Name, enable, DefaultEnabled(app));
            },
            call.CancellationToken
        );

    // Run32 and RunOnce32 need an explicit approval. Other unpackaged entries default to on.
    private static bool DefaultEnabled(StartupApp app) =>
        app.Location == StartupAppLocation.UwpStartupTask
            ? app.ManifestEnabled
            : !Uses32BitRunView(app.Location);

    internal bool? ReadAppState(StartupApp app) =>
        GetAppStateTarget(app) is { } target
            ? DecodeAppState(
                RegistryService.ReadValue(target, logger),
                target.Kind,
                DefaultEnabled(app)
            )
            : null;

    internal static bool? DecodeAppState(
        RegistryValueRead current,
        RegistryValueKind kind,
        bool defaultEnabled
    )
    {
        if (current.State == RegistryReadState.Missing)
            return defaultEnabled;
        if (current.State != RegistryReadState.Present || current.Kind != kind)
            return null;

        return (kind, current.Value) switch
        {
            (RegistryValueKind.DWord, 2 or 4) => true,
            (RegistryValueKind.DWord, 0 or 1 or 3) => false,
            (RegistryValueKind.Binary, byte[] { Length: 12 } data) =>
                BinaryPrimitives.ReadUInt32LittleEndian(data) switch
                {
                    0x02 or 0x06 => true,
                    0x03 or 0x07 => false,
                    _ => null,
                },
            _ => null,
        };
    }

    internal static RegistryItem? GetAppStateTarget(StartupApp app)
    {
        const string currentUser = "HKEY_CURRENT_USER";
        const string localMachine = "HKEY_LOCAL_MACHINE";
        var root = app.Location switch
        {
            StartupAppLocation.UwpStartupTask => currentUser,
            StartupAppLocation.UserStartupFolder => currentUser,
            StartupAppLocation.CommonStartupFolder => localMachine,
            StartupAppLocation.RegistryHKCURun or StartupAppLocation.RegistryHKCURunOnce =>
                currentUser,
            StartupAppLocation.RegistryHKLMRun
            or StartupAppLocation.RegistryHKLMRunOnce
            or StartupAppLocation.RegistryHKLMRun32
            or StartupAppLocation.RegistryHKLMRunOnce32 => localMachine,
            _ => null,
        };
        if (root is null)
            return null;

        var valueName = app.OriginalValueNameOrFileName;
        if (
            app.Location
                is not (
                    StartupAppLocation.UserStartupFolder
                    or StartupAppLocation.CommonStartupFolder
                )
            && !app.PathOrKey.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase)
        )
            return null;

        if (app.Location == StartupAppLocation.UwpStartupTask)
            return string.IsNullOrWhiteSpace(valueName)
                ? null
                : new RegistryItem(
                    $@"{app.PathOrKey}\{valueName}",
                    "State",
                    null,
                    RegistryValueKind.DWord
                );

        return new RegistryItem(
            $@"{root}\{GetApprovedSubKeyPath(app.Location)}",
            valueName,
            null,
            RegistryValueKind.Binary
        );
    }

    internal static OpResult SetAppState(
        OpCall call,
        RegistryItem target,
        string name,
        bool enable,
        bool defaultEnabled
    )
    {
        var current = RegistryService.ReadValue(target, call.Logger);
        var packaged = target.Kind == RegistryValueKind.DWord;
        var enabled = DecodeAppState(current, target.Kind, defaultEnabled);
        if (enabled == enable)
        {
            call.Changes.AddSkip(name, DescribeAppToggle(enable));
            return OpResult.Success();
        }

        if (enabled is null)
            return RecordAppFailure(
                call,
                name,
                enable,
                $"Could not read the startup state for '{name}'."
            );

        if (packaged && current.Value is 3 or 4)
            return RecordAppFailure(
                call,
                name,
                enable,
                $"Startup state is controlled by Windows policy for '{name}'.",
                ChangeKind.Refused
            );

        call.CancellationToken.ThrowIfCancellationRequested();
        return RegistryService.WriteIfUnchanged(
            call,
            new RegistryItem(
                target.Path,
                target.Name,
                packaged ? (object)(enable ? 2 : 1) : BuildApprovedData(enable),
                target.Kind
            ),
            current
        );
    }

    private static byte[] BuildApprovedData(bool enable)
    {
        var data = new byte[12];
        data[0] = enable ? (byte)0x02 : (byte)0x03;
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(4), DateTime.UtcNow.ToFileTime());
        return data;
    }

    private static string DescribeAppToggle(bool enable) =>
        enable ? "Enable startup app" : "Disable startup app";

    private static OpResult RecordAppFailure(
        OpCall call,
        string name,
        bool enable,
        string error,
        ChangeKind kind = ChangeKind.Change
    )
    {
        call.Changes.Add(name, DescribeAppToggle(enable), false, error: error, kind: kind);
        return OpResult.Fail(error);
    }

    /// <summary>
    ///     Retrieves all startup scheduled tasks from the Windows Task Scheduler, including their
    ///     enabled state and icons.
    /// </summary>
    /// <returns>A list of <see cref="StartupTask"/> instances sorted by name.</returns>
    public async Task<List<StartupTask>> GetStartupTasksAsync() =>
        (await ScanStartupTasksAsync().ConfigureAwait(false)).Items;

    internal Task<StartupScan<StartupTask>> ScanStartupTasksAsync() =>
        Task.Run(() =>
            BuildStartupTasks(
                ScheduledTaskService.ScanTasks(ScheduledTaskScope.All, logger, extractIcons: false)
            )
        );

    internal static StartupScan<StartupTask> BuildStartupTasks(ScheduledTaskScan scan)
    {
        var tasks = ScheduledTaskService.SelectStartupTasks(scan.Tasks);
        if (!scan.Succeeded && tasks.Count == 0)
            throw new InvalidOperationException("Could not enumerate startup tasks.");

        var rows = tasks
            .Select(m => new StartupTask
            {
                TaskName = m.Name,
                TaskPath = m.Path,
                Description = m.Description,
                TriggerInfos = [.. m.TriggerInfos],
                ActionSummary = m.ActionSummary,
                IsEnabled = m.IsEnabled,
                IsStateKnown = m.IsStateKnown,
                LogoImage = m.LogoImage,
            })
            .ToList();
        return new(rows, scan.Succeeded);
    }

    /// <summary>
    ///     Enables or disables a startup scheduled task using the Task Scheduler API.
    /// </summary>
    /// <param name="call">The run the toggle records its steps into.</param>
    /// <param name="task">The startup task to toggle.</param>
    /// <param name="enable">
    ///     <see langword="true"/> to enable, <see langword="false"/> to disable.
    /// </param>
    /// <returns>The toggle outcome.</returns>
    public Task<OpResult> ToggleStartupTask(OpCall call, StartupTask task, bool enable)
    {
        ArgumentNullException.ThrowIfNull(call);

        return SetScheduledTaskEnabledAsync(call, GetTaskPath(task), enable);
    }

    internal static string GetTaskPath(StartupTask task) =>
        task.TaskPath.TrimEnd('\\') + "\\" + task.TaskName;

    internal static Task<OpResult> SetScheduledTaskEnabledAsync(
        OpCall call,
        string fullPath,
        bool enable
    ) =>
        Task.Run(
            () =>
            {
                var result = enable
                    ? ScheduledTaskService.EnableTask(call, fullPath)
                    : ScheduledTaskService.DisableTask(call, fullPath);

                return TaskToggleResult(call, fullPath, result);
            },
            call.CancellationToken
        );

    internal static OpResult TaskToggleResult(OpCall call, string fullPath, OpResult result)
    {
        // The optimizer can skip a missing task. A toggle must report that its row is stale.
        if (result.Ok && call.Changes.Changes.Any(step => step.Kind == ChangeKind.NotApplicable))
            return OpResult.Fail(Loc.Instance["ScheduledTasks.Error.TaskNotFound", fullPath]);

        return result;
    }

    /// <summary>
    ///     Extracts the associated icon from an executable path or command string. Expands
    ///     environment variables and searches PATH if needed.
    /// </summary>
    /// <param name="command">The command or file path to extract the icon from.</param>
    /// <returns>
    ///     A frozen <see cref="BitmapSource"/> suitable for cross-thread UI binding, or
    ///     <see langword="null"/> if the icon cannot be extracted.
    /// </returns>
    /// <remarks>
    ///     Uses <c>SHGetFileInfo</c> with <c>SHGFI_LARGEICON</c> (48x48) for higher quality icons
    ///     where possible, falling back to <see cref="Icon.ExtractAssociatedIcon"/> (32x32) if the
    ///     P/Invoke approach fails.
    /// </remarks>
    public static BitmapSource? ExtractIcon(string command)
    {
        try
        {
            var path = ResolveExecutablePath(command);
            if (path == null)
                return null;

            if (IconCache.TryGetValue(path, out var cached))
                return cached;

            var extracted = ExtractIconCore(path);
            IconCache[path] = extracted;
            return extracted;
        }
        catch
        {
            // ignored, fallback to generic or null
        }

        return null;
    }

    private static BitmapSource? ExtractIconCore(string path)
    {
        var iconSource = ExtractIconWithShGetFileInfo(path);
        if (iconSource != null)
            return iconSource;

        using var icon = Icon.ExtractAssociatedIcon(path);
        if (icon != null)
        {
            var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions()
            );
            imageSource.Freeze();
            return imageSource;
        }

        return null;
    }

    private static string? ResolveExecutablePath(string command)
    {
        var path = command.Trim('\"');

        path = Environment.ExpandEnvironmentVariables(path);
        var exeIdx = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            path = path[..(exeIdx + 4)].Trim('\"', ' ', '\'');

        if (!File.Exists(path))
        {
            if (!path.Contains('\\') && !path.Contains('/'))
            {
                path = GetFullPathFromEnvironment(path);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return null;
            }
            else
            {
                return null;
            }
        }

        return path;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags
    );

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private static BitmapSource? ExtractIconWithShGetFileInfo(string path)
    {
        var shfi = new SHFILEINFO();
        var result = SHGetFileInfo(
            path,
            0,
            ref shfi,
            (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_ICON | SHGFI_LARGEICON
        );

        if (result != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
        {
            try
            {
                var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                    shfi.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions()
                );
                imageSource.Freeze();
                return imageSource;
            }
            finally
            {
                NativeMethods.DestroyIcon(shfi.hIcon);
            }
        }

        return null;
    }

    private static partial class NativeMethods
    {
        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyIcon(IntPtr hIcon);
    }

    /// <summary>
    ///     Resolves a file name to its full path by searching the directories listed in the PATH
    ///     environment variable.
    /// </summary>
    /// <param name="fileName">The file name (e.g., "notepad.exe") to resolve.</param>
    /// <returns>The full path if found, otherwise <see langword="null"/>.</returns>
    public static string? GetFullPathFromEnvironment(string fileName)
    {
        if (File.Exists(fileName))
            return Path.GetFullPath(fileName);

        var values = Environment.GetEnvironmentVariable("PATH");
        if (values == null)
            return null;

        foreach (var path in values.Split(Path.PathSeparator))
        {
            var fullPath = Path.Combine(path, fileName);
            if (File.Exists(fullPath))
                return fullPath;
        }

        return null;
    }

    private (string? FilePath, string? Publisher, string? Description) GetAppInfo(string command)
    {
        try
        {
            var path = command.Trim('\"');
            var exeIdx = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
                path = path[..(exeIdx + 4)].Trim('\"', ' ', '\'');

            if (!File.Exists(path))
                if (!path.Contains('\\') && !path.Contains('/'))
                    path = GetFullPathFromEnvironment(path);

            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var fvi = FileVersionInfo.GetVersionInfo(path);
                return (path, fvi.CompanyName, fvi.FileDescription);
            }
        }
        catch
        {
            // Ignored, fallback
        }

        return (null, null, null);
    }
}
