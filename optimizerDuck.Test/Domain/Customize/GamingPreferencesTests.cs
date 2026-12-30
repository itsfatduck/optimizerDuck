using System.IO;
using Microsoft.Win32;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Test.Domain.Customize;

public sealed class GamingPreferencesTests
{
    private const string Capture = @"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string Store = @"HKCU\System\GameConfigStore";
    private const string Policy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR";
    private const string WidgetsPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Dsh";
    private const string Taskbar =
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static RegistryValueRead DWord(int? value) =>
        value is null ? default : new(RegistryReadState.Present, RegistryValueKind.DWord, value);

    private static RegistryValueRead Text(string? value) =>
        value is null ? default : new(RegistryReadState.Present, RegistryValueKind.String, value);

    [Theory]
    [InlineData(null, null, null, null, false)]
    [InlineData(1, 1, null, null, false)]
    [InlineData(1, 1, 0, 0, false)]
    [InlineData(1, 1, 1, 1, true)]
    [InlineData(null, null, 1, null, true)]
    [InlineData(null, null, null, 1, true)]
    [InlineData(1, 1, 0, 1, false)]
    [InlineData(1, 1, 1, 0, true)]
    [InlineData(0, 1, 1, 1, false)]
    [InlineData(1, 0, 1, 1, false)]
    public void Recording_RequiresCapturePermissionAndAnAffirmativePreference(
        int? capture,
        int? dvr,
        int? history,
        int? legacy,
        bool expected
    )
    {
        var actual = Gaming.BackgroundRecording.ReadState(item =>
            (item.Path, item.Name) switch
            {
                (Policy, "AllowGameDVR") => default,
                (Capture, "AppCaptureEnabled") => DWord(capture),
                (Store, "GameDVR_Enabled") => DWord(dvr),
                (Capture, "HistoricalCaptureEnabled") => DWord(history),
                (Store, "GameDVR_HistoricalCaptureEnabled") => DWord(legacy),
                _ => throw new InvalidOperationException(),
            }
        );

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("AppCaptureEnabled")]
    [InlineData("GameDVR_Enabled")]
    [InlineData("HistoricalCaptureEnabled")]
    [InlineData("GameDVR_HistoricalCaptureEnabled")]
    public void Recording_InvalidOrDeniedReadIsNotAMissingPreference(string name)
    {
        RegistryValueRead[] invalid = [new(RegistryReadState.Error), Text("1"), DWord(2)];
        foreach (var value in invalid)
        {
            RegistryValueRead Read(RegistryItem item)
            {
                if (item.Name == name)
                    return value;
                if (
                    name == "GameDVR_HistoricalCaptureEnabled"
                    && item.Name == "HistoricalCaptureEnabled"
                )
                    return default;
                return DWord(1);
            }

            Assert.Throws<IOException>(() => Gaming.BackgroundRecording.ReadState(Read));
        }
    }

    [Fact]
    public void Recording_AnExistingPolicyDisablesRecordingUntilRemoved()
    {
        ICustomizeSetting setting = new Gaming.BackgroundRecording();
        Assert.Equal([Capture, Store, Policy], setting.WatchedRegistryPaths);

        var policy = DWord(0);
        RegistryValueRead Read(RegistryItem item) => item.Path == Policy ? policy : DWord(1);
        Assert.False(Gaming.BackgroundRecording.ReadState(Read));
        policy = default;
        Assert.True(Gaming.BackgroundRecording.ReadState(Read));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, 0, false)]
    [InlineData(null, 1, true)]
    [InlineData(0, null, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    public void Widgets_PolicyTakesPrecedenceOverTheButton(int? policy, int? button, bool expected)
    {
        var actual = Preferences.TaskbarWidgets.ReadState(item =>
            (item.Path, item.Name) switch
            {
                (WidgetsPolicy, "AllowNewsAndInterests") => DWord(policy),
                (Taskbar, "TaskbarDa") => DWord(button),
                _ => throw new InvalidOperationException(),
            }
        );

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void RecordingAndWidgets_DeniedOrMalformedValuesAreUnavailable()
    {
        RegistryValueRead[] invalid = [new(RegistryReadState.Error), Text("1"), DWord(2)];
        foreach (var value in invalid)
        {
            Assert.Throws<IOException>(() =>
                Gaming.BackgroundRecording.ReadState(item => item.Path == Policy ? value : DWord(1))
            );
            Assert.Throws<IOException>(() =>
                Preferences.TaskbarWidgets.ReadState(item =>
                    item.Path == WidgetsPolicy ? value : DWord(1)
                )
            );
            Assert.Throws<IOException>(() =>
                Preferences.TaskbarWidgets.ReadState(item =>
                    item.Path == Taskbar ? value : DWord(1)
                )
            );
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordingAndWidgets_PolicyChangeBlocksAStaleToggleBeforeAnyWrite(bool enabled)
    {
        Assert.True(Gaming.BackgroundRecording.ReadState(_ => DWord(1)));
        Assert.True(Preferences.TaskbarWidgets.ReadState(_ => DWord(1)));
        static OpResult UnexpectedWrite(RegistryItem item) =>
            throw new InvalidOperationException($"Unexpected write to {item.Path}");

        RegistryValueRead[] blocked = [DWord(0), new(RegistryReadState.Error), Text("1"), DWord(2)];
        foreach (var policy in blocked)
        {
            var recording = Gaming.BackgroundRecording.WritePreferences(
                enabled,
                policy,
                UnexpectedWrite
            );
            var widgets = Preferences.TaskbarWidgets.WritePreference(
                enabled,
                policy,
                UnexpectedWrite
            );

            Assert.False(recording.Ok);
            Assert.False(widgets.Ok);
            var key = policy == DWord(0) ? "Customize.Error.ManagedPolicy" : "Common.Unknown";
            Assert.Equal(Loc.Instance[key], recording.Error);
            Assert.Equal(Loc.Instance[key], widgets.Error);
        }
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, 1)]
    [InlineData(false, null)]
    [InlineData(false, 1)]
    public void Widgets_WatchesBothPathsAndOnlyWritesTheButton(bool enabled, int? policy)
    {
        ICustomizeSetting setting = new Preferences.TaskbarWidgets();
        Assert.Equal([Taskbar, WidgetsPolicy], setting.WatchedRegistryPaths);
        var writes = new List<RegistryItem>();
        var result = Preferences.TaskbarWidgets.WritePreference(enabled, DWord(policy), item =>
        {
            writes.Add(item);
            return OpResult.Success();
        });

        Assert.True(result.Ok);
        Assert.Equal(
            new RegistryItem(Taskbar, "TaskbarDa", enabled ? 1 : 0),
            Assert.Single(writes)
        );
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, 1)]
    [InlineData(false, null)]
    [InlineData(false, 1)]
    public void Recording_NeverWritesMachinePolicyAndKeepsManualCaptureOnDisable(
        bool enabled,
        int? policy
    )
    {
        var writes = new List<RegistryItem>();
        var result = Gaming.BackgroundRecording.WritePreferences(enabled, DWord(policy), item =>
        {
            writes.Add(item);
            return OpResult.Success();
        });

        Assert.True(result.Ok);
        var expected = new List<RegistryItem>();
        if (enabled)
        {
            expected.Add(new(Capture, "AppCaptureEnabled", 1));
            expected.Add(new(Store, "GameDVR_Enabled", 1));
        }
        expected.Add(new(Capture, "HistoricalCaptureEnabled", enabled ? 1 : 0));
        expected.Add(new(Store, "GameDVR_HistoricalCaptureEnabled", enabled ? 1 : 0));
        Assert.Equal(expected, writes);
    }

    [Fact]
    public void Recording_ReturnsTheFirstFailureAndAttemptsBothHistoryFlags()
    {
        var first = OpResult.Fail("Denied");
        var writes = 0;
        var result = Gaming.BackgroundRecording.WritePreferences(false, default, _ =>
            ++writes == 1 ? first : OpResult.Fail("Failed")
        );

        Assert.Same(first, result);
        Assert.Equal(2, writes);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("01", true)]
    [InlineData("2", true)]
    public void Acceleration_UsesTheLevelEvenWithNonzeroThresholds(string? level, bool expected)
    {
        var actual = Gaming.MouseAcceleration.ReadState(item =>
            (item.Path, item.Name) switch
            {
                (@"HKCU\Control Panel\Mouse", "MouseSpeed") => Text(level),
                (@"HKCU\Control Panel\Mouse", "MouseThreshold1") => Text("6"),
                (@"HKCU\Control Panel\Mouse", "MouseThreshold2") => Text("10"),
                _ => throw new InvalidOperationException(),
            }
        );

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Acceleration_DeniedOrInvalidLevelIsUnavailable()
    {
        RegistryValueRead[] invalid =
        [
            new(RegistryReadState.Error),
            DWord(1),
            Text(""),
            Text("invalid"),
            Text("-1"),
            Text("3"),
        ];
        foreach (var level in invalid)
            Assert.Throws<IOException>(() => Gaming.MouseAcceleration.ReadState(_ => level));
    }
}
