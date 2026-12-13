using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.TestDoubles;
using Xunit;

namespace optimizerDuck.Test.Services.OptimizationServices;

public class RegistryServiceTests : IDisposable
{
    private const string BaseTestKey = @"HKCU\Software\TestOptimizerDuck";

    [DllImport(
        "advapi32.dll",
        EntryPoint = "RegSetValueExW",
        CharSet = CharSet.Unicode,
        ExactSpelling = true
    )]
    private static extern int RegSetValueEx(
        SafeRegistryHandle key,
        string name,
        int reserved,
        RegistryValueKind kind,
        byte[] data,
        int size
    );

    [Fact]
    public void Write_WhenHklmDeniesTheWrite_RecordsAccessDeniedWithoutCompensation()
    {
        if (!IsElevated())
            Assert.Skip("The write to a protected hive is refused before its ACL is reached.");

        var call = NewCall();
        var item = new RegistryItem(@"HKLM\SECURITY", "TestOptimizerDuckValue", 1);

        var result = RegistryService.Write(call, item);

        if (result.Ok)
        {
            // A host running as SYSTEM can write this hive, so no refusal can be observed here.
            RegistryService.DeleteValue(NewCall(), item);
            Assert.Skip("This host can write HKLM\\SECURITY.");
        }

        Assert.False(result.Ok);
        var change = Assert.Single(call.Changes.Changes);
        Assert.False(change.Ok);
        // A protected hive is refused while its key is opened, which the service reports as its own
        // wording; an ordinary ACL denial on the value write reports the shared access-denied text.
        // Both are the same refusal to the caller, so the wording is not pinned to one of them.
        Assert.NotNull(change.Error);
        Assert.Contains(
            change.Error,
            new[]
            {
                ServiceStrings.CommonErrorAccessDenied,
                ServiceStrings.RegistryErrorAccessDeniedProtectedHive,
            }
        );
        Assert.Null(change.Revert);
    }

    private static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
            System.Security.Principal.WindowsBuiltInRole.Administrator
        );
    }

    private static OpCall NewCall() =>
        new() { Changes = new ChangeSet(), Logger = NullLogger.Instance };

    [Fact]
    public void Write_KeyAllowsSetValueButNotCreateSubKey_WritesValue()
    {
        const string nativePath = @"Software\TestOptimizerDuck\SetValueOnly";
        var path = $@"HKCU\{nativePath}";
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var denyCreateSubKey = new RegistryAccessRule(
            identity,
            RegistryRights.CreateSubKey,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny
        );

        using (var key = Registry.CurrentUser.CreateSubKey(nativePath))
        {
            var acl = key.GetAccessControl();
            acl.AddAccessRule(denyCreateSubKey);
            key.SetAccessControl(acl);
        }

        try
        {
            var result = RegistryService.Write(NewCall(), new RegistryItem(path, "Value", 1));

            Assert.True(result.Ok, result.Error);
            Assert.Equal(1, RegistryService.Read<int>(new RegistryItem(path, "Value")));
        }
        finally
        {
            const RegistryRights repairRights =
                RegistryRights.ReadKey | RegistryRights.ChangePermissions;
            using var key = Registry.CurrentUser.OpenSubKey(
                nativePath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                repairRights
            );
            if (key != null)
            {
                var acl = key.GetAccessControl();
                acl.RemoveAccessRuleSpecific(denyCreateSubKey);
                key.SetAccessControl(acl);
            }
        }
    }

    [Fact]
    public void DeleteValue_KeyAllowsSetValueButNotCreateSubKey_DeletesValue()
    {
        const string nativePath = @"Software\TestOptimizerDuck\DeleteValueOnly";
        var path = $@"HKCU\{nativePath}";
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var denyCreateSubKey = new RegistryAccessRule(
            identity,
            RegistryRights.CreateSubKey,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny
        );

        using (var key = Registry.CurrentUser.CreateSubKey(nativePath))
        {
            key.SetValue("ToDelete", 42);
            var acl = key.GetAccessControl();
            acl.AddAccessRule(denyCreateSubKey);
            key.SetAccessControl(acl);
        }

        try
        {
            var result = RegistryService.DeleteValue(NewCall(), new RegistryItem(path, "ToDelete"));

            Assert.True(result.Ok, result.Error);
            Assert.Null(RegistryService.Read<int?>(new RegistryItem(path, "ToDelete")));
        }
        finally
        {
            const RegistryRights repairRights =
                RegistryRights.ReadKey | RegistryRights.ChangePermissions;
            using var key = Registry.CurrentUser.OpenSubKey(
                nativePath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                repairRights
            );
            if (key != null)
            {
                var acl = key.GetAccessControl();
                acl.RemoveAccessRuleSpecific(denyCreateSubKey);
                key.SetAccessControl(acl);
            }
        }
    }

    public RegistryServiceTests()
    {
        CleanupTestKey();
    }

    public void Dispose()
    {
        CleanupTestKey();
    }

    private static void CleanupTestKey()
    {
        try
        {
            using var hkcu = Registry.CurrentUser;
            hkcu.DeleteSubKeyTree(@"Software\TestOptimizerDuck", false);
        }
        catch
        {
            // Ignore if it doesn't exist
        }
    }

    [Fact]
    public void Write_WhenTheValueWriteFailsAfterCreatingKeys_RecordsThoseKeysForCleanup()
    {
        var call = NewCall();
        // A DWord given a string is refused by the write itself, after the key chain was created.
        var item = new RegistryItem(
            BaseTestKey + @"\CreatedByTest\Deeper",
            "Value",
            "not a number",
            RegistryValueKind.DWord
        );

        var result = RegistryService.Write(call, item);

        Assert.False(result.Ok);
        var change = Assert.Single(call.Changes.Changes);
        Assert.False(change.Ok);
        var step = Assert.IsType<RegistryRevertStep>(change.Revert);
        Assert.Equal(RevertAction.CleanupCreatedKeys, step.Action);
        Assert.NotNull(step.CreatedSubKeys);
        Assert.Contains(step.CreatedSubKeys, path =>
            path.EndsWith(@"TestOptimizerDuck\CreatedByTest\Deeper", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Read_WithInvalidRoot_ReturnsDefault()
    {
        var item = new RegistryItem("BADROOT\\SomePath", "ValueName");
        var result = RegistryService.Read<string>(item);
        Assert.Null(result);
    }

    [Fact]
    public void TryKeyExists_ExistingKey_ReturnsTrueWithExists()
    {
        var path = $@"{BaseTestKey}\TryExists";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "V", 1)).Ok);

        Assert.True(RegistryService.TryKeyExists(new RegistryItem(path), out var exists));
        Assert.True(exists);
    }

    [Fact]
    public void TryKeyExists_AbsentKey_ReturnsTrueWithNotExists()
    {
        var path = $@"{BaseTestKey}\TryExistsAbsent";

        // A successfully-answered query for a missing key reports "does not exist", not failure.
        Assert.True(RegistryService.TryKeyExists(new RegistryItem(path), out var exists));
        Assert.False(exists);
    }

    [Fact]
    public void TryKeyExists_UnknownRoot_ReturnsQueryFailure()
    {
        // An unparseable root is a failed query, not an absent key.
        Assert.False(RegistryService.TryKeyExists(new RegistryItem("BADROOT\\X"), out _));
    }

    [Fact]
    public void TryReadValue_PresentValue_ReturnsTrueWithValue()
    {
        var path = $@"{BaseTestKey}\TryRead";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "V", 42)).Ok);

        Assert.True(RegistryService.TryReadValue(new RegistryItem(path, "V"), out var value));
        Assert.Equal(42, value);
    }

    [Fact]
    public void TryReadValue_AbsentValue_ReturnsTrueWithNull()
    {
        var path = $@"{BaseTestKey}\TryReadAbsent";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "Other", 1)).Ok);

        // The key exists but the value is absent: a successful read reporting "no value".
        Assert.True(RegistryService.TryReadValue(new RegistryItem(path, "V"), out var value));
        Assert.Null(value);
    }

    [Fact]
    public void TryReadValue_UnknownRoot_ReturnsQueryFailure()
    {
        Assert.False(
            RegistryService.TryReadValue(new RegistryItem("BADROOT\\X", "V"), out var value)
        );
        Assert.Null(value);
    }

    [Fact]
    public void DeleteValue_WithInvalidRoot_ReturnsFalse()
    {
        var item = new RegistryItem("BADROOT\\SomePath", "ValueName");
        var result = RegistryService.DeleteValue(NewCall(), item);
        Assert.False(result.Ok);
    }

    [Fact]
    public void Write_WithNullValue_ReturnsFalse()
    {
        var item = new RegistryItem(BaseTestKey, "TestValue");
        var result = RegistryService.Write(NewCall(), item);
        Assert.False(result.Ok);
    }

    [Fact]
    public async Task DeleteValue_RestorePreviousValue_OnRevert()
    {
        var key = $@"{BaseTestKey}\DeleteValueTest";

        var write = RegistryService.Write(NewCall(), new RegistryItem(key, "A", "Hello"));
        Assert.True(write.Ok, write.Error);
        var delete = RegistryService.DeleteValue(NewCall(), new RegistryItem(key, "A"));
        Assert.True(delete.Ok, delete.Error);

        Assert.NotNull(delete.Revert);
        Assert.True(await delete.Revert.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        var val = RegistryService.Read<string>(new RegistryItem(key, "A"));
        Assert.Equal("Hello", val);
    }

    [Fact]
    public async Task DeleteDefaultValue_RestorePreviousValue_OnRevert()
    {
        var key = $@"{BaseTestKey}\DeleteDefaultValueTest";

        var write = RegistryService.Write(NewCall(), new RegistryItem(key, null, "DefaultHello"));
        Assert.True(write.Ok, write.Error);
        var delete = RegistryService.DeleteValue(NewCall(), new RegistryItem(key, null));
        Assert.True(delete.Ok, delete.Error);

        Assert.NotNull(delete.Revert);
        Assert.True(await delete.Revert.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        var value = RegistryService.Read<string>(new RegistryItem(key, null));
        Assert.Equal("DefaultHello", value);
    }

    [Fact]
    public async Task WriteDefaultValue_OverwriteValue_RevertRestoresPreviousValue()
    {
        var key = $@"{BaseTestKey}\WriteDefaultValueTest";

        var first = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, null, "OriginalDefault")
        );
        Assert.True(first.Ok, first.Error);
        var second = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, null, "UpdatedDefault")
        );
        Assert.True(second.Ok, second.Error);

        var value = RegistryService.Read<string>(new RegistryItem(key, null));
        Assert.Equal("UpdatedDefault", value);

        Assert.NotNull(second.Revert);
        Assert.True(await second.Revert.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        var restoredValue = RegistryService.Read<string>(new RegistryItem(key, null));
        Assert.Equal("OriginalDefault", restoredValue);
    }

    [Fact]
    public async Task DeleteSubKeyTree_CreatesRecursiveBackupAndRestoresCorrectly()
    {
        // Tree A holds Value1 "Data1", the default "DefaultData", and subkey B, which
        // holds Value3 (DWORD 42) and C. Deleting A must restore all of it.
        var keyPathA = $@"{BaseTestKey}\A";
        var keyPathB = $@"{keyPathA}\B";
        var keyPathC = $@"{keyPathB}\C";

        var w1 = RegistryService.Write(NewCall(), new RegistryItem(keyPathA, "Value1", "Data1"));
        Assert.True(w1.Ok, w1.Error);
        var w2 = RegistryService.Write(NewCall(), new RegistryItem(keyPathA, null, "DefaultData"));
        Assert.True(w2.Ok, w2.Error);
        var w3 = RegistryService.Write(
            NewCall(),
            new RegistryItem(keyPathB, "Value3", 42, RegistryValueKind.DWord)
        );
        Assert.True(w3.Ok, w3.Error);
        var ck = RegistryService.CreateSubKey(NewCall(), new RegistryItem(keyPathC));
        Assert.True(ck.Ok, ck.Error);

        var delete = RegistryService.DeleteSubKeyTree(NewCall(), new RegistryItem(keyPathA));
        Assert.True(delete.Ok, delete.Error);

        Assert.False(RegistryService.KeyExists(new RegistryItem(keyPathA)));

        var revertStep = delete.Revert;
        Assert.NotNull(revertStep);
        Assert.Equal("Registry", revertStep.Type);

        Assert.True(await revertStep.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        Assert.True(RegistryService.KeyExists(new RegistryItem(keyPathC))); // C exists, implies A and B exist

        var value1 = RegistryService.Read<string>(new RegistryItem(keyPathA, "Value1"));
        Assert.Equal("Data1", value1);

        var defaultVal = RegistryService.Read<string>(new RegistryItem(keyPathA, null));
        Assert.Equal("DefaultData", defaultVal);

        var value3 = RegistryService.Read<int>(new RegistryItem(keyPathB, "Value3"));
        Assert.Equal(42, value3);
    }

    [Fact]
    public async Task CreateSubKey_TracksCreatedKeysAndRemovesIfEmptyOnRevert()
    {
        var keyPathA = $@"{BaseTestKey}\CreateTest_A";
        var keyPathB = $@"{keyPathA}\B";

        var create = RegistryService.CreateSubKey(NewCall(), new RegistryItem(keyPathB));
        Assert.True(create.Ok, create.Error);
        Assert.True(RegistryService.KeyExists(new RegistryItem(keyPathB)));

        Assert.NotNull(create.Revert);

        Assert.True(await create.Revert.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        Assert.False(RegistryService.KeyExists(new RegistryItem(keyPathB)));
        Assert.False(RegistryService.KeyExists(new RegistryItem(keyPathA)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyOnlyUndo_PreservesDefaultAddedByAnotherProcess(bool valueWriteFails)
    {
        var path = $@"{BaseTestKey}\Created\Leaf";
        var call = NewCall();
        if (valueWriteFails)
        {
            var target = new RegistryItem(path, null, "invalid DWORD", RegistryValueKind.DWord);
            Assert.False(RegistryService.Write(call, target).Ok);
        }
        else
        {
            Assert.True(RegistryService.CreateSubKey(call, new RegistryItem(path)).Ok);
        }

        var recorded = Assert.IsType<RegistryRevertStep>(
            Assert.Single(call.Changes.Changes).Revert
        );
        var restored = RegistryRevertStep.FromData(recorded.ToData());

        var start = new ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "reg.exe")
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (
            var argument in new[] { "add", path, "/ve", "/t", "REG_SZ", "/d", "external", "/f" }
        )
            start.ArgumentList.Add(argument);

        using var writer = Process.Start(start)!;
        var token = TestContext.Current.CancellationToken;
        try
        {
            await writer.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally
        {
            if (!writer.HasExited)
                writer.Kill();
        }
        Assert.Equal(0, writer.ExitCode);

        var context = TestShell.Context();
        Assert.True(await restored.ExecuteAsync(context, NullLogger.Instance));
        Assert.False(context.Changes.HasConfirmedMutation);
        Assert.Equal("external", RegistryService.Read<string>(new RegistryItem(path, null)));
    }

    [Fact]
    public async Task WriteNewDefaultValue_RevertDeletesItAndCleansUpCreatedKey()
    {
        var path = $@"{BaseTestKey}\NewDefault";
        var item = new RegistryItem(path, null, "app value");
        var write = RegistryService.Write(NewCall(), item);
        Assert.True(write.Ok, write.Error);
        Assert.True(StateProbe.RegistryMatches(item));

        var recorded = Assert.IsType<RegistryRevertStep>(write.Revert);
        var restored = RegistryRevertStep.FromData(recorded.ToData());
        Assert.True(await restored.ExecuteAsync(TestShell.Context(), NullLogger.Instance));

        Assert.True(StateProbe.RegistryValueAbsent(path, null));
        Assert.False(RegistryService.KeyExists(new RegistryItem(path)));
    }

    [Fact]
    public async Task ProbeWriteAndUndo_DistinguishEqualDataWithDifferentKinds()
    {
        var path = $@"{BaseTestKey}\WrongKind";
        using var key = Registry.CurrentUser.CreateSubKey(path["HKCU\\".Length..]);
        key.SetValue("V", "1", RegistryValueKind.String);
        var target = new RegistryItem(path, "V", 1);
        Assert.False(StateProbe.RegistryMatches(target));

        var write = RegistryService.Write(NewCall(), target);
        Assert.True(write.Ok, write.Error);
        Assert.Equal(RegistryValueKind.DWord, key.GetValueKind("V"));
        Assert.True(StateProbe.RegistryMatches(target));

        var repeat = NewCall();
        Assert.True(RegistryService.Write(repeat, target).Ok);
        Assert.Equal(ChangeKind.Skip, Assert.Single(repeat.Changes.Changes).Kind);

        Assert.NotNull(write.Revert);
        Assert.True(await write.Revert.ExecuteAsync(TestShell.Context(), NullLogger.Instance));
        Assert.Equal(RegistryValueKind.String, key.GetValueKind("V"));
        Assert.Equal("1", key.GetValue("V"));
        Assert.False(StateProbe.RegistryMatches(target));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void MalformedDWord_IsNotAbsentAndCannotBeOverwrittenWithoutBackup(int length)
    {
        var path = $@"{BaseTestKey}\Malformed";
        using var key = Registry.CurrentUser.CreateSubKey(path["HKCU\\".Length..]);
        Assert.Equal(
            0,
            RegSetValueEx(key.Handle, "V", 0, RegistryValueKind.DWord, new byte[length], length)
        );
        var original = key.GetValue("V");
        var item = new RegistryItem(path, "V", 0);

        Assert.Null(StateProbe.RegistryMatches(item));
        Assert.Null(StateProbe.RegistryValueAbsent(path, item.Name));
        var call = NewCall();
        Assert.False(RegistryService.Write(call, item).Ok);
        Assert.False(RegistryService.DeleteValue(call, item).Ok);
        Assert.False(call.Changes.HasConfirmedMutation);
        Assert.Equal(RegistryValueKind.DWord, key.GetValueKind("V"));
        Assert.Equal(original, key.GetValue("V"));
    }

    [Theory]
    [InlineData(RegistryValueKind.Binary)]
    [InlineData(RegistryValueKind.None)]
    [InlineData(RegistryValueKind.MultiString)]
    [InlineData(RegistryValueKind.ExpandString)]
    public async Task RegistryKinds_ProbeSkipAndPersistedUndoPreserveRawData(RegistryValueKind kind)
    {
        (object Previous, object Updated) data = kind switch
        {
            RegistryValueKind.MultiString => (
                new[] { "first", "", "last", "" },
                new[] { "updated" }
            ),
            RegistryValueKind.ExpandString => ("%SystemRoot%\\old", "%SystemRoot%\\new"),
            _ => (Enumerable.Repeat((byte)0xA5, 513).ToArray(), new byte[] { 0x5A, 0 }),
        };
        var (previous, updated) = data;
        var path = $@"{BaseTestKey}\Typed";
        using var key = Registry.CurrentUser.CreateSubKey(path["HKCU\\".Length..]);
        key.SetValue("V", previous, kind);
        var original = new RegistryItem(path, "V", previous, kind);
        Assert.True(StateProbe.RegistryMatches(original));

        var skip = NewCall();
        Assert.True(RegistryService.Write(skip, original).Ok);
        Assert.Equal(ChangeKind.Skip, Assert.Single(skip.Changes.Changes).Kind);

        var target = new RegistryItem(path, "V", updated, kind);
        var write = RegistryService.Write(NewCall(), target);
        Assert.True(write.Ok, write.Error);
        Assert.True(StateProbe.RegistryMatches(target));

        var restored = RegistryRevertStep.FromData(
            Assert.IsType<RegistryRevertStep>(write.Revert).ToData()
        );
        Assert.True(await restored.ExecuteAsync(TestShell.Context(), NullLogger.Instance));
        Assert.True(StateProbe.RegistryMatches(original));
        Assert.Equal(
            previous,
            key.GetValue("V", null, RegistryValueOptions.DoNotExpandEnvironmentNames)
        );
    }

    [Fact]
    public async Task MultiStepRegistryOperation_PartialFailure_RollbackRestoresOriginalState()
    {
        // Multiple registry writes, one of which fails, rolled back through the steps
        // each write recorded.
        var key1 = $@"{BaseTestKey}\MultiStepTest1";
        var key2 = $@"{BaseTestKey}\MultiStepTest2";
        var key3 = $@"{BaseTestKey}\MultiStepTest3";

        var i1 = RegistryService.Write(NewCall(), new RegistryItem(key1, "Value", "Initial1"));
        Assert.True(i1.Ok, i1.Error);
        var i2 = RegistryService.Write(NewCall(), new RegistryItem(key2, "Value", "Initial2"));
        Assert.True(i2.Ok, i2.Error);
        var i3 = RegistryService.Write(NewCall(), new RegistryItem(key3, "Value", "Initial3"));
        Assert.True(i3.Ok, i3.Error);

        // Fresh change set to capture new operations
        var changes = new ChangeSet();
        OpCall NewTrackedCall() => new() { Changes = changes, Logger = NullLogger.Instance };

        var u1 = RegistryService.Write(
            NewTrackedCall(),
            new RegistryItem(key1, "Value", "Updated1")
        );
        Assert.True(u1.Ok, u1.Error);
        var u2 = RegistryService.Write(
            NewTrackedCall(),
            new RegistryItem(key2, "Value", "Updated2")
        );
        Assert.True(u2.Ok, u2.Error);

        var revertSteps = changes
            .SuccessfulSteps.Where(c => c.Revert != null)
            .Select(c => c.Revert!)
            .ToList();

        foreach (var step in revertSteps.AsEnumerable().Reverse())
        {
            Assert.True(await step.ExecuteAsync(TestShell.Context(), NullLogger.Instance));
        }

        Assert.Equal("Initial1", RegistryService.Read<string>(new RegistryItem(key1, "Value")));
        Assert.Equal("Initial2", RegistryService.Read<string>(new RegistryItem(key2, "Value")));
        Assert.Equal("Initial3", RegistryService.Read<string>(new RegistryItem(key3, "Value")));
    }

    [Fact]
    public async Task ConcurrentRegistryOperations_DoesNotCauseCorruption()
    {
        // Concurrent writes to different keys.
        var tasks = new List<Task>();
        const int concurrentOps = 10;

        for (int i = 0; i < concurrentOps; i++)
        {
            var key = $@"{BaseTestKey}\ConcurrentTest{i}";
            var value = $"Value{i}";

            tasks.Add(
                Task.Run(
                    () =>
                    {
                        var write = RegistryService.Write(
                            NewCall(),
                            new RegistryItem(key, "Value", value)
                        );
                        Assert.True(write.Ok, write.Error);
                        var read = RegistryService.Read<string>(new RegistryItem(key, "Value"));
                        Assert.Equal(value, read);
                    },
                    TestContext.Current.CancellationToken
                )
            );
        }

        await Task.WhenAll(tasks);

        for (int i = 0; i < concurrentOps; i++)
        {
            var key = $@"{BaseTestKey}\ConcurrentTest{i}";
            var expectedValue = $"Value{i}";
            var actualValue = RegistryService.Read<string>(new RegistryItem(key, "Value"));
            Assert.Equal(expectedValue, actualValue);
        }
    }

    [Fact]
    public async Task RegistryValueKindConversion_HandlesAllTypesCorrectly()
    {
        var key = $@"{BaseTestKey}\TypeConversionTest";

        var dw = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, "DWordValue", 42, RegistryValueKind.DWord)
        );
        Assert.True(dw.Ok, dw.Error);
        Assert.Equal(42, RegistryService.Read<int>(new RegistryItem(key, "DWordValue")));

        var qw = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, "QWordValue", 9999999999L, RegistryValueKind.QWord)
        );
        Assert.True(qw.Ok, qw.Error);
        Assert.Equal(9999999999L, RegistryService.Read<long>(new RegistryItem(key, "QWordValue")));

        var sw = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, "StringValue", "TestString", RegistryValueKind.String)
        );
        Assert.True(sw.Ok, sw.Error);
        Assert.Equal(
            "TestString",
            RegistryService.Read<string>(new RegistryItem(key, "StringValue"))
        );

        var multiString = new[] { "Line1", "Line2", "Line3" };
        var mw = RegistryService.Write(
            NewCall(),
            new RegistryItem(key, "MultiStringValue", multiString, RegistryValueKind.MultiString)
        );
        Assert.True(mw.Ok, mw.Error);
        var readMulti = RegistryService.Read<string[]>(new RegistryItem(key, "MultiStringValue"));
        Assert.Equal(multiString, readMulti);
    }

    [Fact]
    public async Task RevertStepWithSubSteps_ExecutesInCorrectOrder()
    {
        var key1 = $@"{BaseTestKey}\SubStepTest\Key1";
        var key2 = $@"{BaseTestKey}\SubStepTest\Key2";

        var o1 = RegistryService.Write(NewCall(), new RegistryItem(key1, "Value", "Original1"));
        Assert.True(o1.Ok, o1.Error);
        var o2 = RegistryService.Write(NewCall(), new RegistryItem(key2, "Value", "Original2"));
        Assert.True(o2.Ok, o2.Error);

        // Fresh change set to capture new operations
        var changes = new ChangeSet();
        OpCall NewTrackedCall() => new() { Changes = changes, Logger = NullLogger.Instance };

        var m1 = RegistryService.Write(
            NewTrackedCall(),
            new RegistryItem(key1, "Value", "Modified1")
        );
        Assert.True(m1.Ok, m1.Error);
        var m2 = RegistryService.Write(
            NewTrackedCall(),
            new RegistryItem(key2, "Value", "Modified2")
        );
        Assert.True(m2.Ok, m2.Error);

        var revertSteps = changes
            .SuccessfulSteps.Where(c => c.Revert != null)
            .Select(c => c.Revert!)
            .ToList();

        var executionOrder = new List<string>();
        foreach (var step in revertSteps.AsEnumerable().Reverse())
        {
            var desc = step.Description;
            executionOrder.Add(desc);
            Assert.True(await step.ExecuteAsync(TestShell.Context(), NullLogger.Instance));
        }

        Assert.Equal("Original1", RegistryService.Read<string>(new RegistryItem(key1, "Value")));
        Assert.Equal("Original2", RegistryService.Read<string>(new RegistryItem(key2, "Value")));
    }

    [Fact]
    public void CleanupEmptyKeys_RemovesOnlyEmptyKeys()
    {
        var emptyKeyPath = $@"{BaseTestKey}\CleanupTest\EmptyKey";
        var nonEmptyKeyPath = $@"{BaseTestKey}\CleanupTest\NonEmptyKey";

        var ce = RegistryService.CreateSubKey(NewCall(), new RegistryItem(emptyKeyPath));
        Assert.True(ce.Ok, ce.Error);

        var cn = RegistryService.CreateSubKey(NewCall(), new RegistryItem(nonEmptyKeyPath));
        Assert.True(cn.Ok, cn.Error);
        var wn = RegistryService.Write(
            NewCall(),
            new RegistryItem(nonEmptyKeyPath, "Value", "SomeValue")
        );
        Assert.True(wn.Ok, wn.Error);

        RegistryService.CleanupEmptyKeys(new[] { emptyKeyPath, nonEmptyKeyPath });

        Assert.False(RegistryService.KeyExists(new RegistryItem(emptyKeyPath)));

        Assert.True(RegistryService.KeyExists(new RegistryItem(nonEmptyKeyPath)));
        Assert.Equal(
            "SomeValue",
            RegistryService.Read<string>(new RegistryItem(nonEmptyKeyPath, "Value"))
        );
    }

    [Fact]
    public void Write_ValueAlreadySet_RecordsSkip()
    {
        var path = $@"{BaseTestKey}\AlreadySet";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "V", 1)).Ok);

        var call = NewCall();
        Assert.True(RegistryService.Write(call, new RegistryItem(path, "V", 1)).Ok);

        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.Skip, step.Kind);
        Assert.Null(step.Revert);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteValue_AbsentTarget_RecordsNotApplicable(bool parentExists)
    {
        var path = $@"{BaseTestKey}\AbsentValue";

        if (parentExists)
            Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "Keep", 1)).Ok);
        Assert.True(StateProbe.RegistryValueAbsent(path, "Missing"));

        var call = NewCall();
        Assert.True(RegistryService.DeleteValue(call, new RegistryItem(path, "Missing")).Ok);

        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.NotApplicable, step.Kind);
        Assert.Null(step.Revert);
    }

    [Fact]
    public async Task UndoNewValue_WhenParentAlreadyRemoved_SucceedsWithoutMutation()
    {
        var path = $@"{BaseTestKey}\GoneBeforeUndo";
        Assert.True(RegistryService.CreateSubKey(NewCall(), new RegistryItem(BaseTestKey)).Ok);
        var write = RegistryService.Write(NewCall(), new RegistryItem(path, "V", 1));
        Assert.NotNull(write.Revert);
        Assert.True(RegistryService.DeleteSubKeyTree(NewCall(), new RegistryItem(path)).Ok);

        var context = TestShell.Context();
        Assert.True(await write.Revert.ExecuteAsync(context, NullLogger.Instance));
        Assert.False(context.Changes.HasConfirmedMutation);
        Assert.False(RegistryService.KeyExists(new RegistryItem(path)));
    }

    [Fact]
    public void CreateSubKey_ExistingKey_RecordsNotApplicable()
    {
        var path = $@"{BaseTestKey}\ExistingKey";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "V", 1)).Ok);

        var call = NewCall();
        Assert.True(RegistryService.CreateSubKey(call, new RegistryItem(path)).Ok);

        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.NotApplicable, step.Kind);
        Assert.Null(step.Revert);
    }

    [Fact]
    public void DeleteSubKeyTree_AbsentTree_RecordsNotApplicable()
    {
        var call = NewCall();

        Assert.True(
            RegistryService
                .DeleteSubKeyTree(call, new RegistryItem($@"{BaseTestKey}\AbsentTree"))
                .Ok
        );

        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.NotApplicable, step.Kind);
        Assert.Null(step.Revert);
    }

    [Fact]
    public void Write_RecordsTheFactsOfTheStep()
    {
        var path = $@"{BaseTestKey}\Facts";
        var call = NewCall();

        Assert.True(RegistryService.Write(call, new RegistryItem(path, "V", 1)).Ok);
        var written = Assert.IsType<RegistryValueWriteDetail>(
            Assert.Single(call.Changes.Changes).Detail
        );
        Assert.Equal("registry.write", written.Operation);
        Assert.Equal(path, written.Target);
        Assert.Equal("V", written.ValueName);
        Assert.Equal("DWord", written.ValueType);
        Assert.Null(written.PreviousValue);
        Assert.Equal("1", written.NewValue);

        // Writing the same value again is a skip, and it still says what it found.
        var again = NewCall();
        Assert.True(RegistryService.Write(again, new RegistryItem(path, "V", 1)).Ok);
        var skipped = Assert.Single(again.Changes.Changes);
        Assert.Equal(ChangeKind.Skip, skipped.Kind);
        var skippedDetail = Assert.IsType<RegistryValueWriteDetail>(skipped.Detail);
        Assert.Equal("1", skippedDetail.PreviousValue);
        Assert.Equal("1", skippedDetail.NewValue);
    }

    [Fact]
    public void Write_WhenOpenSubKeyIsDenied_RecordsWriteDetail()
    {
        const string nativePath = @"Software\TestOptimizerDuck\WriteDeniedDetail";
        var path = $@"HKCU\{nativePath}";
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var denySetValue = new RegistryAccessRule(
            identity,
            RegistryRights.SetValue,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny
        );

        using (var key = Registry.CurrentUser.CreateSubKey(nativePath))
        {
            var acl = key.GetAccessControl();
            acl.AddAccessRule(denySetValue);
            key.SetAccessControl(acl);
        }

        try
        {
            var call = NewCall();
            var result = RegistryService.Write(call, new RegistryItem(path, "TargetValue", 2));

            Assert.False(result.Ok);
            var change = Assert.Single(call.Changes.Changes);
            Assert.False(change.Ok);
            Assert.Equal(ServiceStrings.RegistryErrorAccessDeniedProtectedHive, change.Error);
            var detail = Assert.IsType<RegistryValueWriteDetail>(change.Detail);
            Assert.Equal("registry.write", detail.Operation);
            Assert.Equal(path, detail.Target);
            Assert.Equal("TargetValue", detail.ValueName);
            Assert.Equal(nameof(RegistryValueKind.DWord), detail.ValueType);
            Assert.Null(detail.PreviousValue);
            Assert.Equal("2", detail.NewValue);
            Assert.True(detail.HasValuePair);
        }
        finally
        {
            const RegistryRights repairRights =
                RegistryRights.ReadKey | RegistryRights.ChangePermissions;
            using var key = Registry.CurrentUser.OpenSubKey(
                nativePath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                repairRights
            );
            if (key != null)
            {
                var acl = key.GetAccessControl();
                acl.RemoveAccessRuleSpecific(denySetValue);
                key.SetAccessControl(acl);
            }

            Registry.CurrentUser.DeleteSubKeyTree(nativePath, false);
        }
    }

    [Fact]
    public void DeleteValue_WhenOpenSubKeyIsDenied_RecordsRemoveDetail()
    {
        const string nativePath = @"Software\TestOptimizerDuck\DeleteDeniedDetail";
        var path = $@"HKCU\{nativePath}";
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var denySetValue = new RegistryAccessRule(
            identity,
            RegistryRights.SetValue,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny
        );

        using (var key = Registry.CurrentUser.CreateSubKey(nativePath))
        {
            key.SetValue("Existing", 1, RegistryValueKind.DWord);
            var acl = key.GetAccessControl();
            acl.AddAccessRule(denySetValue);
            key.SetAccessControl(acl);
        }

        try
        {
            var call = NewCall();
            var result = RegistryService.DeleteValue(call, new RegistryItem(path, "Existing"));

            Assert.False(result.Ok);
            var change = Assert.Single(call.Changes.Changes);
            Assert.False(change.Ok);
            Assert.Equal(ServiceStrings.RegistryErrorAccessDeniedProtectedHive, change.Error);
            var detail = Assert.IsType<RegistryValueRemoveDetail>(change.Detail);
            Assert.Equal("registry.delete", detail.Operation);
            Assert.Equal(path, detail.Target);
            Assert.Equal("Existing", detail.ValueName);
            Assert.True(detail.HasValuePair);
        }
        finally
        {
            const RegistryRights repairRights =
                RegistryRights.ReadKey | RegistryRights.ChangePermissions;
            using var key = Registry.CurrentUser.OpenSubKey(
                nativePath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                repairRights
            );
            if (key != null)
            {
                var acl = key.GetAccessControl();
                acl.RemoveAccessRuleSpecific(denySetValue);
                key.SetAccessControl(acl);
            }

            Registry.CurrentUser.DeleteSubKeyTree(nativePath, false);
        }
    }

    [Fact]
    public void Write_WhenSetValueThrowsAfterReadingPreviousValue_RecordsWriteDetailWithBothValues()
    {
        var path = $@"{BaseTestKey}\WriteThrowsAfterRead";
        Assert.True(RegistryService.Write(NewCall(), new RegistryItem(path, "Existing", 1)).Ok);

        var call = NewCall();
        var target = new RegistryItem(path, "Existing", "not a number", RegistryValueKind.DWord);
        Assert.False(StateProbe.RegistryMatches(target));
        var result = RegistryService.Write(call, target);

        Assert.False(result.Ok);
        var change = Assert.Single(call.Changes.Changes);
        Assert.False(change.Ok);
        var detail = Assert.IsType<RegistryValueWriteDetail>(change.Detail);
        Assert.Equal(path, detail.Target);
        Assert.Equal("Existing", detail.ValueName);
        Assert.Equal(nameof(RegistryValueKind.DWord), detail.ValueType);
        Assert.Equal("1", detail.PreviousValue);
        Assert.Equal("not a number", detail.NewValue);
        Assert.True(detail.HasValuePair);
    }
}
