using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Cleanup;
using optimizerDuck.Services.UI;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.Services.UI;

public sealed class DiskCleanupServiceTests : IDisposable
{
    private readonly DirectoryInfo fixture = Directory.CreateTempSubdirectory(
        "optimizerDuck-cleanup-"
    );
    private readonly List<string> junctions = [];

    private string Scope => Path.Combine(fixture.FullName, "scope");
    private string Outside => Path.Combine(fixture.FullName, "outside");
    private DiskCleanupService Service => new(NullLogger<DiskCleanupService>.Instance, Scope);

    [Fact]
    public async Task ScanAndClean_ExcludeJunctionTargetAndPruneOnlyOrdinaryEmptyDirectories()
    {
        var ordinary = Write(Scope, @"nested\child\data", "abc");
        Write(Scope, "top", "defgh");
        var outsideFile = Write(Outside, @"nested\keep", "outside scope");
        var emptyOutside = Directory.CreateDirectory(Path.Combine(Outside, "empty"));
        var link = CreateJunction(Scope, "linked", Outside);

        var item = Item(Scope);
        await Service.ScanAsync(item);
        Assert.True(item.IsScanned);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(8, item.SizeBytes);
        Assert.Equal(8, (await Clean(item)).FreedBytes);

        Assert.False(File.Exists(ordinary));
        Assert.False(Directory.Exists(Path.Combine(Scope, "nested")));
        Assert.True(Directory.Exists(Scope));
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
        Assert.Equal("outside scope", File.ReadAllText(outsideFile));
        Assert.True(Directory.Exists(emptyOutside.FullName));
        await Service.ScanAsync(item);
        Assert.Equal(0, item.FileCount);
        Assert.Equal(0, (await Clean(item)).FreedBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nested")]
    public async Task ScanAndClean_RejectRootAtOrBelowJunction(string subdirectory)
    {
        Directory.CreateDirectory(Scope);
        var outsideFile = Write(Outside, @"nested\keep", "outside scope");
        var link = CreateJunction(Scope, "linked", Outside);
        var item = Item(Path.Combine(link, subdirectory));
        await AssertExcluded(item);
        Assert.Equal("outside scope", File.ReadAllText(outsideFile));
    }

    [Fact]
    public async Task ScanAndClean_RejectParentTraversalInSelectedRoot()
    {
        Directory.CreateDirectory(Scope);
        var outsideFile = Write(Outside, "keep", "outside scope");
        await AssertExcluded(Item(Path.Combine(Scope, "..", "outside")));
        Assert.Equal("outside scope", File.ReadAllText(outsideFile));
    }

    [Fact]
    public async Task ScanAndClean_SkipFileSymbolicLink()
    {
        Directory.CreateDirectory(Scope);
        var outsideFile = Write(Outside, "keep", "outside scope");
        var link = Path.Combine(Scope, "file-link");
        try
        {
            File.CreateSymbolicLink(link, outsideFile);
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException && (ex.HResult & 0xffff) == 1314)
        {
            Assert.Skip(
                "Windows requires Developer Mode or the symbolic-link privilege for this fixture."
            );
        }

        await AssertExcluded(Item(Scope));
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
        Assert.Equal("outside scope", File.ReadAllText(outsideFile));
    }

    [Fact]
    public async Task Clean_RechecksDirectoryReplacedSinceScan()
    {
        var initial = Write(Scope, @"cache\old", "abc");
        var outsideFile = Write(Outside, "keep", "outside scope");
        var item = Item(Scope);
        await Service.ScanAsync(item);
        Assert.Equal(3, item.SizeBytes);
        File.Delete(initial);
        Directory.Delete(Path.Combine(Scope, "cache"));
        CreateJunction(Scope, "cache", Outside);

        Assert.Equal(0, (await Clean(item)).FreedBytes);
        Assert.Equal("outside scope", File.ReadAllText(outsideFile));
    }

    [Fact]
    public async Task ScanAndClean_ProtectTempDotNetIncludingDirectlySelectedDescendants()
    {
        var scratchFile = Write(Scope, @".net\package\thumbcache_active", "active package");
        var emptyScratch = Directory.CreateDirectory(Path.Combine(Scope, ".net", "empty"));
        Write(Scope, @".net-other\data", "abc");
        Write(Scope, @"unrelated\.net\data", "de");

        var item = Item(Scope);
        await Service.ScanAsync(item);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(5, item.SizeBytes);
        Assert.Equal(5, (await Clean(item)).FreedBytes);
        await AssertExcluded(Item(Path.Combine(Scope, ".net")));
        await AssertExcluded(Item(Path.GetDirectoryName(scratchFile)!, "Thumbnails"));
        Assert.Equal("active package", File.ReadAllText(scratchFile));
        Assert.True(Directory.Exists(emptyScratch.FullName));
        Assert.False(Directory.Exists(Path.Combine(Scope, ".net-other")));
    }

    [Fact]
    public async Task Thumbnails_OnlyProcessesMatchingTopLevelFiles()
    {
        var cache = Write(Scope, "thumbcache_12.db", "abc");
        var upperCase = Write(Scope, "THUMBCACHE_13.db", "z");
        var unrelated = Write(Scope, "iconcache_12.db", "keep");
        var noSeparator = Write(Scope, "thumbcache14.db", "keep");
        var nested = Write(Scope, @"thumbcache_dir\thumbcache_nested.db", "nested");
        var empty = Directory.CreateDirectory(Path.Combine(Scope, "thumbcache_empty"));
        var item = Item(Scope, "Thumbnails");
        await Service.ScanAsync(item);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(4, item.SizeBytes);
        Assert.Equal(4, (await Clean(item)).FreedBytes);
        Assert.False(File.Exists(cache));
        Assert.False(File.Exists(upperCase));
        Assert.Equal("keep", File.ReadAllText(unrelated));
        Assert.Equal("keep", File.ReadAllText(noSeparator));
        Assert.Equal("nested", File.ReadAllText(nested));
        Assert.True(Directory.Exists(empty.FullName));
    }

    [Fact]
    public async Task ScanAndClean_LongPath_UsesCurrentFileSize()
    {
        var nested = Path.Combine(new string('a', 180), new string('b', 180), new string('c', 160));
        var file = Write(Scope, nested, "one");
        Write(Scope, "empty", string.Empty);
        var item = Item(Scope);
        await Service.ScanAsync(item);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(3, item.SizeBytes);

        File.WriteAllText(file, "longer");
        await Service.ScanAsync(item);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(6, item.SizeBytes);

        File.WriteAllText(file, "last");
        Assert.Equal((4L, true), await Clean(item));
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData(FileAttributes.System)]
    [InlineData(FileAttributes.Hidden)]
    public async Task ScanAndClean_HiddenOrSystem_SkipsFilesAndFolders(FileAttributes excluded)
    {
        var file = Write(Scope, "excluded", "keep");
        var nested = Write(Scope, @"folder\nested", "keep");
        File.SetAttributes(file, excluded);
        File.SetAttributes(Path.GetDirectoryName(nested)!, excluded);
        Write(Scope, "visible", "abc");

        var item = Item(Scope);
        await Service.ScanAsync(item);

        Assert.Equal(1, item.FileCount);
        Assert.Equal(3, item.SizeBytes);
        Assert.Equal((3L, true), await Clean(item));
        Assert.Equal("keep", File.ReadAllText(file));
        Assert.Equal("keep", File.ReadAllText(nested));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Process_CanceledBeforeTraversal_SkipsCountingAndDeletion(bool delete)
    {
        var file = Write(Scope, @"nested\file", "keep");
        var result = DiskCleanupTree.Process(
            Scope,
            "TempFiles",
            Scope,
            delete,
            new CancellationToken(canceled: true)
        );

        Assert.Equal(default(DiskCleanupTree.Metrics), result);
        Assert.Equal("keep", File.ReadAllText(file));
    }

    [Fact]
    public async Task Scan_MissingPath_ReportsErrorOnlyForMissingTempRoot()
    {
        Write(Scope, "file", "keep");
        var missing = Path.Combine(fixture.FullName, "missing");

        var token = TestContext.Current.CancellationToken;
        var unavailableTemp = DiskCleanupTree.Process(Scope, "TempFiles", missing, false, token);
        var missingTarget = DiskCleanupTree.Process(missing, "TempFiles", Scope, false, token);

        Assert.Equal(new DiskCleanupTree.Metrics(0, 0, 0, 1, 2), unavailableTemp);
        Assert.Equal(default(DiskCleanupTree.Metrics), missingTarget);

        var unavailable = Item(Scope);
        await new DiskCleanupService(NullLogger<DiskCleanupService>.Instance, missing).ScanAsync(
            unavailable
        );
        Assert.False(unavailable.IsScanned);
        Assert.True(unavailable.HasScanErrors);
        Assert.False(unavailable.ShowActions);

        var absent = Item(missing);
        await Service.ScanAsync(absent);
        Assert.True(absent.IsScanned);
        Assert.False(absent.HasScanErrors);
        Assert.Equal(0, absent.SizeBytes);
    }

    [Fact]
    public async Task Scan_DeniedDirectory_CountsAccessibleSiblingsAndRecoversOnRetry()
    {
        Write(Scope, "visible", "abc");
        Write(Scope, @"restricted\file", "keep");
        var restricted = new DirectoryInfo(Path.Combine(Scope, "restricted"));
        var item = Item(Scope);
        using var identity = WindowsIdentity.GetCurrent();
        var deny = new FileSystemAccessRule(
            identity.User!,
            FileSystemRights.ListDirectory,
            AccessControlType.Deny
        );
        var permissions = restricted.GetAccessControl();
        permissions.AddAccessRule(deny);
        restricted.SetAccessControl(permissions);
        try
        {
            var result = DiskCleanupTree.Process(
                Scope,
                "TempFiles",
                Scope,
                delete: false,
                TestContext.Current.CancellationToken
            );

            Assert.Equal(new DiskCleanupTree.Metrics(3, 1, 0, 1, 5), result);
            await Service.ScanAsync(item);
            Assert.True(item.HasScanErrors);
            Assert.Equal(3, item.SizeBytes);
            Assert.Equal(1, item.FileCount);
            Assert.True(item.ShowActions);
        }
        finally
        {
            permissions.RemoveAccessRuleSpecific(deny);
            restricted.SetAccessControl(permissions);
        }

        await Service.ScanAsync(item);
        Assert.False(item.HasScanErrors);
        Assert.True(item.IsScanned);
        Assert.Equal(7, item.SizeBytes);
        Assert.Equal(2, item.FileCount);
    }

    [Fact]
    public async Task WindowsUpdate_CleanupIncludesRecentAndNewlyArrivedDownloads()
    {
        var old = Write(Scope, "old", "1234");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddYears(-1));
        var recent = Write(Scope, "recent", "abc");
        var item = Item(Scope, "WindowsUpdate");
        await Service.ScanAsync(item);
        Assert.Equal(2, item.FileCount);
        Assert.Equal(7, item.SizeBytes);

        var added = Write(Scope, "new", "ab");
        Assert.Equal((9L, true), await Clean(item));
        Assert.False(File.Exists(old));
        Assert.False(File.Exists(recent));
        Assert.False(File.Exists(added));
    }

    [Fact]
    public async Task Clean_PreservesLockedAndHiddenFilesAndContinuesWithSiblings()
    {
        var locked = Write(Scope, @"busy\locked", "busy");
        var hidden = Write(Scope, "hidden", "hidden");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Write(Scope, "removable", "abc");
        var item = Item(Scope);
        var call = new OpCall { Logger = NullLogger.Instance };
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Service.ScanAsync(item);
            Assert.Equal(2, item.FileCount);
            Assert.Equal(7, item.SizeBytes);

            var result = await Service.CleanAsync(call, item);
            Assert.Equal(3, result.FreedBytes);
            Assert.False(result.Succeeded);
        }
        Assert.Collection(
            call.Changes.Changes,
            step =>
            {
                Assert.True(step.Ok);
                Assert.Equal(ChangeKind.Irreversible, step.Kind);
            },
            step =>
            {
                Assert.False(step.Ok);
                Assert.Equal(32, step.NativeErrorCode);
            }
        );
        Assert.Equal("busy", File.ReadAllText(locked));
        Assert.Equal("hidden", File.ReadAllText(hidden));
    }

    [Fact]
    public void GetCleanupItems_RecycleBinItem_HasNoCommandPath()
    {
        var item = DiskCleanupService.GetCleanupItems().Single(i => i.Id == "RecycleBin");
        Assert.True(item.IsCommand);
        Assert.Empty(item.Path);
        Assert.False(item.CanOpenFolder);
    }

    [Fact]
    public async Task Clean_RecordsAnEmptyDirectoryRemovalEvenWhenNoBytesAreFreed()
    {
        var child = Directory.CreateDirectory(Path.Combine(Scope, "empty"));
        var call = new OpCall { Logger = NullLogger.Instance };

        Assert.Equal((0L, true), await Service.CleanAsync(call, Item(Scope)));

        Assert.False(Directory.Exists(child.FullName));
        Assert.Equal(ChangeKind.Irreversible, Assert.Single(call.Changes.Changes).Kind);
    }

    [Fact]
    public async Task CleanRecycleBin_CancelledAfterProbeDoesNotEmpty()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new DiskCleanupService(
            NullLogger<DiskCleanupService>.Instance,
            Scope,
            () =>
            {
                cancellation.Cancel();
                return (new(10, 1), 0);
            },
            () =>
                throw new InvalidOperationException(
                    "A cancelled cleanup must not empty the Recycle Bin."
                )
        );
        var call = new OpCall
        {
            Logger = NullLogger.Instance,
            CancellationToken = cancellation.Token,
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.CleanAsync(call, Item(string.Empty, "RecycleBin"))
        );
    }

    private Task<(long FreedBytes, bool Succeeded)> Clean(CleanupItem item) =>
        Service.CleanAsync(new OpCall { Logger = NullLogger.Instance }, item);

    private async Task AssertExcluded(CleanupItem item)
    {
        await Service.ScanAsync(item);
        Assert.Equal(0, item.FileCount);
        Assert.Equal(0, item.SizeBytes);
        Assert.Equal((0L, true), await Clean(item));
    }

    private static CleanupItem Item(string path, string id = "TempFiles") =>
        new()
        {
            Id = id,
            Path = path,
            Icon = SymbolRegular.Document24,
        };

    private static string Write(string root, string name, string content)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string CreateJunction(string parent, string name, string target)
    {
        var link = Path.Combine(parent, name);
        var start = new ProcessStartInfo(
            "cmd.exe",
            "/d /v:off /c mklink /J \"%DUCK_LINK%\" \"%DUCK_TARGET%\" >nul"
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            Environment = { ["DUCK_LINK"] = link, ["DUCK_TARGET"] = target },
        };
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
        junctions.Add(link);
        return link;
    }

    public void Dispose()
    {
        foreach (var link in junctions.Where(Directory.Exists))
            Directory.Delete(link, recursive: false);
        fixture.Delete(recursive: true);
    }
}
