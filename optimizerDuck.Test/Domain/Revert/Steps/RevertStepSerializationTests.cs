using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Test.TestDoubles;

namespace optimizerDuck.Test.Domain.Revert.Steps;

public class RevertStepSerializationTests
{
    [Fact]
    public void ShellRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new ShellRevertStep
        {
            ShellType = ShellType.CMD,
            Command = "sc config TestService start= auto",
        };

        var json = original.ToData();
        var restored = ShellRevertStep.FromData(json);

        Assert.Equal(original.ShellType, restored.ShellType);
        Assert.Equal(original.Command, restored.Command);
        Assert.Equal(original.Type, restored.Type);
    }

    [Fact]
    public void HibernationRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new HibernationRevertStep { WasPresent = true };

        var json = original.ToData();
        var restored = HibernationRevertStep.FromData(json);

        Assert.True(restored.WasPresent);
        Assert.Equal("Hibernation", restored.Type);
        Assert.Equal(original.Type, restored.Type);
    }

    [Fact]
    public void HibernationRevertStep_MissingFlag_MeansUnknown()
    {
        // An unknown state restores nothing, so a revert cannot create a hibernation file
        // that never existed.
        var restored = HibernationRevertStep.FromData(new JsonObject());

        Assert.Null(restored.WasPresent);
        Assert.True(restored.StateUnknown);
    }

    [Fact]
    public void ShellRevertStep_PowerShell_RoundTrip()
    {
        var original = new ShellRevertStep
        {
            ShellType = ShellType.PowerShell,
            Command = "Set-ItemProperty -Path 'HKLM:\\Test' -Name 'Value' -Value 0",
        };

        var json = original.ToData();
        var restored = ShellRevertStep.FromData(json);

        Assert.Equal(ShellType.PowerShell, restored.ShellType);
        Assert.Equal(original.Command, restored.Command);
    }

    [Fact]
    public void ShellRevertStep_WithEmptyCommand_RoundTrip()
    {
        var original = new ShellRevertStep { ShellType = ShellType.CMD, Command = "" };

        var json = original.ToData();
        var restored = ShellRevertStep.FromData(json);

        Assert.Equal(string.Empty, restored.Command);
    }

    [Fact]
    public void ServiceRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new ServiceRevertStep
        {
            ServiceName = "wuauserv",
            OriginalStartupType = ServiceStartupType.Automatic,
        };

        var json = original.ToData();
        var restored = ServiceRevertStep.FromData(json);

        Assert.Equal(original.ServiceName, restored.ServiceName);
        Assert.Equal(original.OriginalStartupType, restored.OriginalStartupType);
        Assert.Equal(original.Type, restored.Type);
    }

    [Fact]
    public void ServiceRevertStep_Disabled_RoundTrip()
    {
        var original = new ServiceRevertStep
        {
            ServiceName = "Spooler",
            OriginalStartupType = ServiceStartupType.Disabled,
        };

        var json = original.ToData();
        var restored = ServiceRevertStep.FromData(json);

        Assert.Equal("Spooler", restored.ServiceName);
        Assert.Equal(ServiceStartupType.Disabled, restored.OriginalStartupType);
    }

    [Fact]
    public void ServiceRevertStep_Manual_RoundTrip()
    {
        var original = new ServiceRevertStep
        {
            ServiceName = "MpsSvc",
            OriginalStartupType = ServiceStartupType.Manual,
        };

        var json = original.ToData();
        var restored = ServiceRevertStep.FromData(json);

        Assert.Equal(ServiceStartupType.Manual, restored.OriginalStartupType);
    }

    [Fact]
    public void ServiceRevertStep_DelayedStart_RoundTrip()
    {
        var original = new ServiceRevertStep
        {
            ServiceName = "WpnService",
            OriginalStartupType = ServiceStartupType.AutomaticDelayedStart,
        };

        var json = original.ToData();
        var restored = ServiceRevertStep.FromData(json);

        Assert.Equal(ServiceStartupType.AutomaticDelayedStart, restored.OriginalStartupType);
    }

    [Fact]
    public void ServiceRevertStep_EmptyServiceName_RoundTrip()
    {
        var original = new ServiceRevertStep
        {
            ServiceName = "",
            OriginalStartupType = ServiceStartupType.Manual,
        };

        var json = original.ToData();
        var restored = ServiceRevertStep.FromData(json);

        Assert.Equal(string.Empty, restored.ServiceName);
    }

    [Fact]
    public async Task ServiceRevertStep_BlankName_FailsBeforeCallingTheProvider()
    {
        var context = TestShell.Context();
        var step = new ServiceRevertStep { ServiceName = " " };

        await Assert.ThrowsAsync<StepExecutionException>(() =>
            step.ExecuteAsync(context, NullLogger.Instance)
        );
        Assert.Empty(context.Changes.Changes);
    }

    [Theory]
    [InlineData("""{"ServiceName":"Test"}""")]
    [InlineData("""{"ServiceName":"Test","OriginalStartupType":null}""")]
    [InlineData("""{"ServiceName":"Test","OriginalStartupType":99}""")]
    [InlineData("""{"ServiceName":"Test","OriginalStartupType":"Manual,Disabled"}""")]
    [InlineData("""{"OriginalStartupType":"Automatic"}""")]
    public void ServiceRevertStep_InvalidBackup_RejectsInventedTargets(string payload)
    {
        var data = JsonNode.Parse(payload)!.AsObject();
        Assert.Throws<FormatException>(() => ServiceRevertStep.FromData(data));
    }

    [Theory]
    [InlineData("2")]
    [InlineData("\"2\"")]
    public void ServiceRevertStep_DefinedNumericStartupType_IsPreserved(string value)
    {
        var data = new JsonObject
        {
            ["ServiceName"] = "Test",
            ["OriginalStartupType"] = JsonNode.Parse(value),
        };

        var step = ServiceRevertStep.FromData(data);
        Assert.Equal(ServiceStartupType.Disabled, step.OriginalStartupType);
    }

    [Theory]
    [InlineData("""{"OriginalEnabled":true}""")]
    [InlineData("""{"FullPath":null,"OriginalEnabled":true}""")]
    [InlineData("""{"FullPath":"  ","OriginalEnabled":false}""")]
    public void ScheduledTaskRevertStep_MissingPath_RejectsBackup(string payload)
    {
        var data = JsonNode.Parse(payload)!.AsObject();
        Assert.Throws<FormatException>(() => ScheduledTaskRevertStep.FromData(data));
    }

    [Fact]
    public void ScheduledTaskRevertStep_LegacyBooleanString_IsPreserved()
    {
        var data = new JsonObject { ["FullPath"] = @"\Test", ["OriginalEnabled"] = "true" };
        Assert.True(ScheduledTaskRevertStep.FromData(data).OriginalEnabled);
    }

    [Fact]
    public void ScheduledTaskRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new ScheduledTaskRevertStep
        {
            FullPath = @"\Microsoft\Windows\TestTask",
            OriginalEnabled = true,
        };

        var json = original.ToData();
        var restored = ScheduledTaskRevertStep.FromData(json);

        Assert.Equal(original.FullPath, restored.FullPath);
        Assert.Equal(original.OriginalEnabled, restored.OriginalEnabled);
        Assert.Equal(original.Type, restored.Type);
    }

    [Fact]
    public void ScheduledTaskRevertStep_DisabledTask_RoundTrip()
    {
        var original = new ScheduledTaskRevertStep
        {
            FullPath = @"\MyApp\Updater",
            OriginalEnabled = false,
        };

        var json = original.ToData();
        var restored = ScheduledTaskRevertStep.FromData(json);

        Assert.False(restored.OriginalEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScheduledTaskRevertStep_WithBothEnabledStates_RoundTrip(bool originalState)
    {
        var original = new ScheduledTaskRevertStep
        {
            FullPath = @"\Test\Task",
            OriginalEnabled = originalState,
        };

        var json = original.ToData();
        var restored = ScheduledTaskRevertStep.FromData(json);

        Assert.Equal(originalState, restored.OriginalEnabled);
    }

    [Fact]
    public void UsbPowerRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new UsbPowerRevertStep
        {
            States =
            [
                new UsbPowerRevertStep.DeviceState
                {
                    InstanceName = @"USB\VID_1234\ABC123",
                    Enable = true,
                },
                new UsbPowerRevertStep.DeviceState
                {
                    InstanceName = @"USB\VID_5678\DEF456",
                    Enable = false,
                },
            ],
        };

        var json = original.ToData();
        var restored = UsbPowerRevertStep.FromData(json);

        Assert.Equal(original.Type, restored.Type);
        Assert.Equal(original.States.Count, restored.States.Count);
        Assert.Equal(original.States[0].InstanceName, restored.States[0].InstanceName);
        Assert.Equal(original.States[0].Enable, restored.States[0].Enable);
        Assert.Equal(original.States[1].InstanceName, restored.States[1].InstanceName);
        Assert.Equal(original.States[1].Enable, restored.States[1].Enable);
    }

    [Fact]
    public void UsbPowerRevertStep_ExplicitEmptyStates_RoundTripsWithoutQueryingHardware()
    {
        var empty = new UsbPowerRevertStep();
        var restored = UsbPowerRevertStep.FromData(empty.ToData());
        Assert.Empty(restored.States);
        Assert.True(
            restored.Execute(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, _ =>
                throw new InvalidOperationException("An empty v1 snapshot requires no hardware")
            )
        );
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"States":[null]}""")]
    [InlineData("""{"States":[{"InstanceName":"A"}]}""")]
    [InlineData("""{"States":[{"InstanceName":" ","Enable":false}]}""")]
    [InlineData("""{"States":[{"InstanceName":"A","Enable":null}]}""")]
    [InlineData(
        """{"States":[{"InstanceName":"A","Enable":false},{"InstanceName":"a","Enable":true}]}"""
    )]
    public void UsbPowerRevertStep_MalformedBackupFailsClosed(string payload)
    {
        var data = JsonNode.Parse(payload)!.AsObject();
        Assert.Throws<System.Text.Json.JsonException>(() => UsbPowerRevertStep.FromData(data));
    }

    [Fact]
    public void UsbPowerRevertStep_DeserializesPayloadWrittenBeforeTheConversion()
    {
        // Literal on-disk shape produced by the PowerShell-era implementation; the step must keep
        // reading it now that restoring goes through the in-process WMI client.
        var json = JsonNode
            .Parse(
                """{"States":[{"InstanceName":"USB\\ROOT_HUB30\\5&1&0_0","Enable":true},{"InstanceName":"USB\\ROOT_HUB30\\5&2&0_0","Enable":false}]}"""
            )!
            .AsObject();

        var restored = UsbPowerRevertStep.FromData(json);

        Assert.Equal("UsbPower", restored.Type);
        Assert.Equal(2, restored.States.Count);
        Assert.Equal(@"USB\ROOT_HUB30\5&1&0_0", restored.States[0].InstanceName);
        Assert.True(restored.States[0].Enable);
        Assert.False(restored.States[1].Enable);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousDWord_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "DWordValue",
            Value = 42,
            Kind = RegistryValueKind.DWord,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(original.Action, restored.Action);
        Assert.Equal(original.Path, restored.Path);
        Assert.Equal(original.Name, restored.Name);
        Assert.Equal(original.Kind, restored.Kind);
        Assert.Equal(42, restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousQWord_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "QWordValue",
            Value = 9999999999L,
            Kind = RegistryValueKind.QWord,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RegistryValueKind.QWord, restored.Kind);
        Assert.Equal(9999999999L, restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousString_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKCU\Software\Test",
            Name = "StringValue",
            Value = "Hello World",
            Kind = RegistryValueKind.String,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal("Hello World", restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousExpandString_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "ExpandValue",
            Value = "%PATH%",
            Kind = RegistryValueKind.ExpandString,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RegistryValueKind.ExpandString, restored.Kind);
        Assert.Equal("%PATH%", restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousMultiString_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "MultiValue",
            Value = new[] { "Line1", "Line2", "Line3" },
            Kind = RegistryValueKind.MultiString,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RegistryValueKind.MultiString, restored.Kind);
        var restoredArray = Assert.IsType<string[]>(restored.Value);
        Assert.Equal(["Line1", "Line2", "Line3"], restoredArray);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousBinary_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "BinaryValue",
            Value = new byte[] { 0x01, 0x02, 0xFF, 0x00 },
            Kind = RegistryValueKind.Binary,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RegistryValueKind.Binary, restored.Kind);
        var restoredBytes = Assert.IsType<byte[]>(restored.Value);
        Assert.Equal([0x01, 0x02, 0xFF, 0x00], restoredBytes);
    }

    [Fact]
    public void RegistryRevertStep_RestorePreviousNullValue_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "NullValue",
            Value = null,
            Kind = RegistryValueKind.String,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Null(restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_NoPreviousValue_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.NoPreviousValue,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "OldValue",
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RevertAction.NoPreviousValue, restored.Action);
        Assert.Equal("OldValue", restored.Name);
        Assert.Null(restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_DefaultValueName_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = null,
            Value = "DefaultData",
            Kind = RegistryValueKind.String,
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Null(restored.Name);
        Assert.Equal("DefaultData", restored.Value);
    }

    [Fact]
    public void RegistryRevertStep_RestoreKeyAction_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestoreKey,
            Path = @"HKLM\SOFTWARE\Test",
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RevertAction.RestoreKey, restored.Action);
        Assert.Equal(@"HKLM\SOFTWARE\Test", restored.Path);
    }

    [Fact]
    public void RegistryRevertStep_DeleteKeyAction_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.DeleteKey,
            Path = @"HKLM\SOFTWARE\Test\SubKey",
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RevertAction.DeleteKey, restored.Action);
        Assert.Null(restored.Name);
    }

    [Fact]
    public void RegistryRevertStep_WithCreatedSubKeys_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKLM\SOFTWARE\Test",
            Name = "Value",
            Value = 1,
            Kind = RegistryValueKind.DWord,
            CreatedSubKeys = new List<string>
            {
                @"HKLM\SOFTWARE\Test\NewKey\SubKey",
                @"HKLM\SOFTWARE\Test\NewKey",
            },
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.NotNull(restored.CreatedSubKeys);
        Assert.Equal(2, restored.CreatedSubKeys.Count);
        Assert.Contains(restored.CreatedSubKeys, k => k.Contains("NewKey"));
    }

    [Fact]
    public async Task RegistryRevertStep_EmptyTree_CannotSucceed()
    {
        var step = new RegistryRevertStep { Action = RevertAction.RestoreKeyTree, SubSteps = [] };
        var context = TestShell.Context();

        await Assert.ThrowsAsync<StepExecutionException>(() =>
            step.ExecuteAsync(context, NullLogger.Instance)
        );
        Assert.Empty(context.Changes.Changes);
    }

    [Theory]
    [InlineData("""{"Action":"RestorePrevious","Path":"HKCU\\K","Kind":"String","Value":null}""")]
    [InlineData("""{"Action":"NoPreviousValue","Path":"HKCU\\K","Kind":"Unknown"}""")]
    [InlineData(
        """{"Action":"NoPreviousValue","Path":"HKCU\\K","Name":"V","Kind":"DWord","Value":1}"""
    )]
    [InlineData("""{"Action":"RestoreKey","Kind":"Unknown"}""")]
    [InlineData("""{"Action":"RestoreKey","Path":" ","Kind":"Unknown"}""")]
    [InlineData("""{"Action":"DeleteKey,RestoreKey","Path":"HKCU\\K","Kind":"Unknown"}""")]
    [InlineData("""{"Action":99,"Path":"HKCU\\K","Kind":"Unknown"}""")]
    [InlineData("""{"Action":"RestoreKey","Path":"HKCU\\K","Kind":99}""")]
    [InlineData(
        """{"Action":"CleanupCreatedKeys","Path":"HKCU\\K","Kind":"Unknown","CreatedSubKeys":["HKCU\\K",null]}"""
    )]
    public void RegistryRevertStep_InvalidBackup_RejectsIncompleteTargets(string payload)
    {
        var data = JsonNode.Parse(payload)!.AsObject();
        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(data));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""[{"Action":"RestoreKey","Path":"HKCU\\K","Kind":"Unknown"},null]""")]
    [InlineData("""[{"Action":"RestoreKey","Path":"HKCU\\K","Kind":"Unknown"},42]""")]
    [InlineData(
        """[{"Action":"RestoreKeyTree","Path":"HKCU\\K","Kind":"Unknown","SubSteps":[]}]"""
    )]
    public void RegistryRevertStep_MalformedSubSteps_RejectsEntireTree(string children)
    {
        var data = new RegistryRevertStep
        {
            Action = RevertAction.RestoreKeyTree,
            Path = @"HKCU\K",
        }.ToData();
        data["SubSteps"] = JsonNode.Parse(children);
        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(data));
    }

    [Theory]
    [InlineData(RevertAction.DeleteKey, @"HKCU\Software\Test\Child")]
    [InlineData(RevertAction.NoPreviousValue, @"HKCU\Software\Test")]
    [InlineData(RevertAction.RestoreKey, @"HKCU\Software\Test2\Child")]
    [InlineData(RevertAction.RestoreKey, @"HKCU\Software")]
    [InlineData(RevertAction.RestorePrevious, @"HKLM\Software\Test")]
    [InlineData(RevertAction.RestorePrevious, @"HKCU\Elsewhere")]
    public void RegistryRevertStep_InvalidLaterChild_RejectsEntireTree(
        RevertAction action,
        string path
    )
    {
        var data = TreeWithChild(
            new RegistryRevertStep
            {
                Action = action,
                Path = path,
                Name = "V",
                Kind = RegistryValueKind.String,
                Value = action == RevertAction.RestorePrevious ? "original" : null,
            }
        );

        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(data));
    }

    [Fact]
    public void RegistryRevertStep_TreeCannotDeleteAValueThroughNullData()
    {
        var child = new RegistryRevertStep
        {
            Action = RevertAction.RestorePrevious,
            Path = @"HKCU\Software\Test",
            Kind = RegistryValueKind.String,
            Name = "V",
            Value = null,
        };
        Assert.Null(RegistryRevertStep.FromData(child.ToData()).Value);
        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(TreeWithChild(child)));
    }

    [Fact]
    public void RegistryRevertStep_TreeChildCannotCleanUpAnAncestor()
    {
        var data = TreeWithChild(
            new RegistryRevertStep
            {
                Action = RevertAction.RestorePrevious,
                Path = @"HKCU\Software\Test\Child",
                Name = "V",
                Kind = RegistryValueKind.DWord,
                Value = 1,
                CreatedSubKeys = [@"HKCU\Software"],
            }
        );

        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(data));
    }

    [Fact]
    public void RegistryRevertStep_TreeAllowsRootAliasesAndDescendants()
    {
        const string path = @"HKEY_CURRENT_USER\Software\\TEST\Child\";
        var data = TreeWithChild(
            new RegistryRevertStep
            {
                Action = RevertAction.RestorePrevious,
                Path = path,
                Name = null,
                Kind = RegistryValueKind.DWord,
                Value = 1,
            }
        );

        var restored = RegistryRevertStep.FromData(data);
        Assert.Equal(path, restored.SubSteps![1].Path);
    }

    private static JsonObject TreeWithChild(RegistryRevertStep child) =>
        new RegistryRevertStep
        {
            Action = RevertAction.RestoreKeyTree,
            Path = @"HKCU:\Software\Test",
            SubSteps =
            [
                new RegistryRevertStep
                {
                    Action = RevertAction.RestoreKey,
                    Path = @"HKCU\Software\Test",
                },
                child,
            ],
        }.ToData();

    [Theory]
    [InlineData(@"HKCU")]
    [InlineData(@"HKCU\Software\Tes")]
    [InlineData(@"HKCU\Software\Test2")]
    [InlineData(@"HKLM\Software\Test")]
    [InlineData(@"HKCU\Software\Test\Child\Untracked")]
    public void RegistryRevertStep_CleanupRequiresCreatedKeysOnTheTargetPath(string path)
    {
        var data = new RegistryRevertStep
        {
            Action = RevertAction.CleanupCreatedKeys,
            Path = @"HKCU\Software\Test\Child",
            CreatedSubKeys = [@"HKCU\Software\Test", path],
        }.ToData();

        Assert.Throws<FormatException>(() => RegistryRevertStep.FromData(data));
    }

    [Fact]
    public void RegistryRevertStep_CleanupAllowsCreatedParentsAndTheTarget()
    {
        string[] created = [@"HKEY_CURRENT_USER\Software\TEST", @"HKCU:\Software\Test\\Child\"];
        var data = new RegistryRevertStep
        {
            Action = RevertAction.CleanupCreatedKeys,
            Path = @"HKCU\Software\Test\Child",
            CreatedSubKeys = created,
        }.ToData();

        Assert.Equal(created, RegistryRevertStep.FromData(data).CreatedSubKeys);
    }

    [Fact]
    public void RegistryRevertStep_WithSubSteps_RoundTrip()
    {
        var original = new RegistryRevertStep
        {
            Action = RevertAction.RestoreKeyTree,
            Path = @"HKLM\SOFTWARE\TestTree",
            SubSteps =
            [
                new RegistryRevertStep
                {
                    Action = RevertAction.RestoreKey,
                    Path = @"HKLM\SOFTWARE\TestTree\SubKeyA",
                },
                new RegistryRevertStep
                {
                    Action = RevertAction.RestorePrevious,
                    Path = @"HKLM\SOFTWARE\TestTree\SubKeyA",
                    Name = "Value1",
                    Value = "Data1",
                    Kind = RegistryValueKind.String,
                },
            ],
        };

        var json = original.ToData();
        var restored = RegistryRevertStep.FromData(json);

        Assert.Equal(RevertAction.RestoreKeyTree, restored.Action);
        Assert.NotNull(restored.SubSteps);
        Assert.Equal(2, restored.SubSteps.Count);
        Assert.Equal(RevertAction.RestoreKey, restored.SubSteps[0].Action);
        Assert.Equal(RevertAction.RestorePrevious, restored.SubSteps[1].Action);
        Assert.Equal("Value1", restored.SubSteps[1].Name);
    }

    [Fact]
    public void PowerSettingRevertStep_RoundTrip_PreservesAllProperties()
    {
        var original = new PowerSettingRevertStep
        {
            SchemeId = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e"),
            SubgroupId = Guid.Parse("54533251-82be-4824-96c1-47b60b740d00"),
            SettingId = Guid.Parse("893dee8e-2bef-41e0-89c6-b55d0929964c"),
            PreviousAcValue = 100u,
            PreviousDcValue = 50u,
        };

        var json = original.ToData();
        var restored = PowerSettingRevertStep.FromData(json);

        Assert.Equal(original.SchemeId, restored.SchemeId);
        Assert.Equal(original.SubgroupId, restored.SubgroupId);
        Assert.Equal(original.SettingId, restored.SettingId);
        Assert.Equal(100u, restored.PreviousAcValue);
        Assert.Equal(50u, restored.PreviousDcValue);
        Assert.Equal("PowerSetting", restored.Type);
    }

    [Fact]
    public void PowerSettingRevertStep_MissingValues_ThrowsFailClosed()
    {
        Assert.Throws<StepExecutionException>(() =>
            PowerSettingRevertStep.FromData(new JsonObject())
        );
    }
}
