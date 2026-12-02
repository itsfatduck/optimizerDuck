using System.Reflection;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.UI;

namespace optimizerDuck.Test.Domain.Optimizations;

public class CrossVersionRegistryTargetsTests
{
    private static RegistryItem[] GetDeclaredRegistryItems(DeclarativeOptimization optimization)
    {
        var property = typeof(DeclarativeOptimization).GetProperty(
            "RegistryItems",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        return (RegistryItem[])property.GetValue(optimization)!;
    }

    [Fact]
    public void DisableAutoLogger_KeepsLwtNetLogAndExcludesWdiDiagnosticLoggers()
    {
        var items = GetDeclaredRegistryItems(new SecurityAndPrivacy.DisableAutoLogger());

        Assert.Contains(
            items,
            item => item.Path.EndsWith(@"\Autologger\LwtNetLog", StringComparison.OrdinalIgnoreCase)
        );
        Assert.DoesNotContain(
            items,
            item => item.Path.EndsWith(@"\Autologger\DiagLog", StringComparison.OrdinalIgnoreCase)
        );
        Assert.DoesNotContain(
            items,
            item =>
                item.Path.EndsWith(@"\Autologger\WdiContextLog", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void DisableDiagnosticAutoLoggers_TargetsDiagLogAndWdiContextLogAndRequiresReboot()
    {
        var optimization = new SecurityAndPrivacy.DisableDiagnosticAutoLoggers();
        var items = GetDeclaredRegistryItems(optimization);

        Assert.Equal(2, items.Length);
        Assert.Contains(
            items,
            item => item.Path.EndsWith(@"\Autologger\DiagLog", StringComparison.OrdinalIgnoreCase)
        );
        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\Autologger\WdiContextLog", StringComparison.OrdinalIgnoreCase)
        );
        Assert.Equal(RestartRequirement.Reboot, optimization.Metadata.RequiresRestart);
    }

    [Fact]
    public void DisableBackgroundApps_Windows10_IncludesLegacySearchToggleAndPolicyKeys()
    {
        var items = Performance.DisableBackgroundApps.BuildRegistryItems(isWindows11OrGreater: false);

        Assert.Equal(3, items.Length);
        Assert.Contains(items, item => item.Name == "GlobalUserDisabled");
        Assert.Contains(items, item => item.Name == "LetAppsRunInBackground");
        Assert.Contains(items, item => item.Name == "BackgroundAppGlobalToggle");
    }

    [Fact]
    public void DisableBackgroundApps_Windows11_OmitsLegacySearchToggle()
    {
        var items = Performance.DisableBackgroundApps.BuildRegistryItems(isWindows11OrGreater: true);

        Assert.Equal(2, items.Length);
        Assert.Contains(items, item => item.Name == "GlobalUserDisabled");
        Assert.Contains(items, item => item.Name == "LetAppsRunInBackground");
        Assert.DoesNotContain(items, item => item.Name == "BackgroundAppGlobalToggle");
    }

    [Fact]
    public void DisableStartMenuWebSearch_Windows10_IncludesBingSearchEnabledAndSearchPolicies()
    {
        var items = UserExperience.DisableStartMenuWebSearch.BuildRegistryItems(
            isWindows11OrGreater: false,
            isWindows11_26H2OrGreater: false
        );

        Assert.Equal(3, items.Length);
        Assert.Contains(items, item => item.Name == "BingSearchEnabled");
        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\Windows Search", StringComparison.OrdinalIgnoreCase)
                && item.Name == "ConnectedSearchUseWeb"
                && Equals(item.Value, 0)
        );
        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\Windows Search", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableWebSearch"
                && Equals(item.Value, 1)
        );
        Assert.DoesNotContain(items, item => item.Name == "DisableSearchBoxSuggestions");
    }

    [Fact]
    public void DisableStartMenuWebSearch_Windows11_OmitsBingSearchEnabledAndSearchBoxSuggestions()
    {
        var items = UserExperience.DisableStartMenuWebSearch.BuildRegistryItems(
            isWindows11OrGreater: true,
            isWindows11_26H2OrGreater: false
        );

        Assert.Equal(2, items.Length);
        Assert.DoesNotContain(items, item => item.Name == "BingSearchEnabled");
        Assert.DoesNotContain(items, item => item.Name == "DisableSearchBoxSuggestions");
        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\Windows Search", StringComparison.OrdinalIgnoreCase)
                && item.Name == "ConnectedSearchUseWeb"
                && Equals(item.Value, 0)
        );
        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\Windows Search", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableWebSearch"
                && Equals(item.Value, 1)
        );
    }

    [Fact]
    public void DisableExplorerSearchHistory_TargetsHkcuExplorerPolicyAndSetsGroupPolicy()
    {
        var optimization = new UserExperience.DisableExplorerSearchHistory();
        var items = GetDeclaredRegistryItems(optimization);

        var item = Assert.Single(items);
        Assert.Equal(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", item.Path);
        Assert.Equal("DisableSearchBoxSuggestions", item.Name);
        Assert.Equal(1, Assert.IsType<int>(item.Value));
        Assert.True(optimization.SetsGroupPolicy);
    }

    [Fact]
    public void DisableStartMenuWebSearch_Windows11_26H2_UsesSearchSettingsToggleOnly()
    {
        var items = UserExperience.DisableStartMenuWebSearch.BuildRegistryItems(
            isWindows11OrGreater: true,
            isWindows11_26H2OrGreater: true
        );

        var item = Assert.Single(items);
        Assert.Equal(
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings",
            item.Path
        );
        Assert.Equal("IsGlobalWebSearchProviderToggleEnabled", item.Name);
        Assert.Equal(0, Assert.IsType<int>(item.Value));
    }

    [Fact]
    public void DisableTelemetry_Windows10_IncludesLegacyEdgeDataOptIn()
    {
        var items = SecurityAndPrivacy.DisableTelemetry.BuildRegistryItems(
            isWindows11OrGreater: false
        );

        Assert.Contains(
            items,
            item => item.Name == "MicrosoftEdgeDataOptIn" && Equals(item.Value, 0)
        );
        Assert.Contains(items, item => item.Name == "AllowTelemetry");
    }

    [Fact]
    public void DisableTelemetry_Windows11_OmitsLegacyEdgeDataOptIn()
    {
        var items = SecurityAndPrivacy.DisableTelemetry.BuildRegistryItems(
            isWindows11OrGreater: true
        );

        Assert.DoesNotContain(items, item => item.Name == "MicrosoftEdgeDataOptIn");
        Assert.Contains(items, item => item.Name == "AllowTelemetry");
        Assert.Contains(items, item => item.Name == "DisableInventory");
    }

    [Fact]
    public void DisableLocationTracking_Pre1803_IncludesLegacyKeysAndExcludesWiFiSenseSchema()
    {
        var items = SecurityAndPrivacy.DisableLocationTracking.BuildRegistryItems(
            isWindows10_1803OrGreater: false
        );

        Assert.Contains(items, item => item.Name == "SensorPermissionState");
        Assert.Contains(
            items,
            item => item.Path.EndsWith(@"\Geolocation", StringComparison.OrdinalIgnoreCase)
        );
        Assert.Contains(
            items,
            item => item.Path.EndsWith(@"\lfsvc\Service\Configuration", StringComparison.OrdinalIgnoreCase)
        );
        Assert.DoesNotContain(
            items,
            item => item.Path.Contains(@"PolicyManager\default\WiFi", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void DisableLocationTracking_1803AndLater_UsesConsentStoreAndOmitsLegacyKeys()
    {
        var items = SecurityAndPrivacy.DisableLocationTracking.BuildRegistryItems(
            isWindows10_1803OrGreater: true
        );

        Assert.Equal(4, items.Length);
        Assert.Contains(items, item => item.Name == "DisableLocation");
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Path.EndsWith(@"\ConsentStore\location", StringComparison.OrdinalIgnoreCase)
                && Equals(item.Value, "Deny")
        );
        Assert.DoesNotContain(items, item => item.Name == "SensorPermissionState");
        Assert.DoesNotContain(
            items,
            item => item.Path.Contains(@"PolicyManager\default\WiFi", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void DisableAdvertisingAndSuggestions_UsesUserHiveForUserScopedPolicies()
    {
        var items = GetDeclaredRegistryItems(
            new SecurityAndPrivacy.DisableAdvertisingAndSuggestions()
        );

        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "Enabled"
        );
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableTailoredExperiencesWithDiagnosticData"
        );
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableThirdPartySuggestions"
        );
    }

    [Fact]
    public void DisableRecall_TargetsOfficialKeysAndOmitsTurnOffSavingSnapshots()
    {
        var items = GetDeclaredRegistryItems(new AI.DisableRecall());

        Assert.Equal(3, items.Length);
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableAIDataAnalysis"
        );
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "DisableAIDataAnalysis"
        );
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "AllowRecallEnablement"
        );
        Assert.DoesNotContain(items, item => item.Name == "TurnOffSavingSnapshots");
    }

    [Fact]
    public void DisableCopilot_KeepsUserPolicyAndShellBlockWithoutHklmUserPolicy()
    {
        var items = GetDeclaredRegistryItems(new AI.DisableCopilot());

        Assert.Equal(3, items.Length);
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "TurnOffWindowsCopilot"
        );
        Assert.DoesNotContain(
            items,
            item =>
                item.Path.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "TurnOffWindowsCopilot"
        );
        Assert.Contains(items, item => item.Name == "ShowCopilotButton");
        Assert.Contains(items, item => item.Name == "{CB3B0003-8088-4EDE-8769-8B354AB2FF8C}");
    }

    [Fact]
    public void DisableEdgeAI_KeepsLegacyCdpPolicyAndAddsModernPolicies()
    {
        var items = GetDeclaredRegistryItems(new AI.DisableEdgeAI());

        Assert.Contains(items, item => item.Name == "CopilotCDPPageContext" && Equals(item.Value, 0));
        Assert.Contains(
            items,
            item => item.Name == "EdgeEntraCopilotPageContext" && Equals(item.Value, 0)
        );
        Assert.Contains(items, item => item.Name == "AIGenThemesEnabled" && Equals(item.Value, 0));
    }

    [Fact]
    public void DisableActivityHistory_KeepsOfficialPoliciesAndOmitsUndocumentedConsentKey()
    {
        var items = GetDeclaredRegistryItems(new SecurityAndPrivacy.DisableActivityHistory());

        Assert.Equal(2, items.Length);
        Assert.Contains(items, item => item.Name == "PublishUserActivities");
        Assert.Contains(items, item => item.Name == "UploadUserActivities");
        Assert.DoesNotContain(items, item => item.Name == "PublishUserActivitiesOnUserConsent");
    }

    [Fact]
    public void DisableSearchWebView2_WritesBothEnabledStateAndEnabledStateOptions()
    {
        var items = GetDeclaredRegistryItems(new Performance.DisableSearchWebView2());

        Assert.Equal(2, items.Length);
        Assert.Contains(items, item => item.Name == "EnabledState" && Equals(item.Value, 1));
        Assert.Contains(items, item => item.Name == "EnabledStateOptions" && Equals(item.Value, 0));
    }

    [Fact]
    public void DisableContentDeliveryManager_IncludesModernSubscriptionsAndOmitsCustomizeOwnedKey()
    {
        var items = GetDeclaredRegistryItems(
            new SecurityAndPrivacy.DisableContentDeliveryManager()
        );

        Assert.Contains(items, item => item.Name == "SoftLandingEnabled" && Equals(item.Value, 0));
        Assert.Contains(
            items,
            item => item.Name == "SubscribedContent-310093Enabled" && Equals(item.Value, 0)
        );
        Assert.Contains(
            items,
            item => item.Name == "SubscribedContent-338393Enabled" && Equals(item.Value, 0)
        );
        Assert.Contains(
            items,
            item => item.Name == "SubscribedContent-353694Enabled" && Equals(item.Value, 0)
        );
        Assert.Contains(
            items,
            item => item.Name == "SubscribedContent-353696Enabled" && Equals(item.Value, 0)
        );
        Assert.DoesNotContain(items, item => item.Name == "SystemPaneSuggestionsEnabled");
    }

    [Fact]
    public void DisableVisualEffects_IncludesCustomVisualFxSetting()
    {
        var items = GetDeclaredRegistryItems(new UserExperience.DisableVisualEffects());

        Assert.Contains(
            items,
            item =>
                item.Path.EndsWith(@"\VisualEffects", StringComparison.OrdinalIgnoreCase)
                && item.Name == "VisualFXSetting"
                && Equals(item.Value, 3)
        );
    }

    [Fact]
    public void DisableStartRecommended_TargetsBothHklmAndHkcu()
    {
        var items = GetDeclaredRegistryItems(new UserExperience.DisableStartRecommended());

        Assert.Equal(2, items.Length);
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "HideRecommendedSection"
                && Equals(item.Value, 1)
        );
        Assert.Contains(
            items,
            item =>
                item.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                && item.Name == "HideRecommendedSection"
                && Equals(item.Value, 1)
        );
    }

    [Fact]
    public void BingSearch_Windows10Pre2004_RequiresLegacyToggleAndMakesPolicyOptional()
    {
        var toggles = Preferences.BingSearch.BuildRegistryToggles(
            isWindows11OrGreater: false,
            isWindows10_2004OrGreater: false
        );

        Assert.Equal(2, toggles.Count);
        var legacy = Assert.Single(toggles, t => t.Name == "BingSearchEnabled");
        var policy = Assert.Single(toggles, t => t.Name == "DisableSearchBoxSuggestions");
        Assert.False(legacy.IsOptional);
        Assert.True(policy.IsOptional);
    }

    [Fact]
    public void BingSearch_Windows102004AndLater_RequiresPolicyToggleAndMakesLegacyOptional()
    {
        var toggles = Preferences.BingSearch.BuildRegistryToggles(
            isWindows11OrGreater: false,
            isWindows10_2004OrGreater: true
        );

        Assert.Equal(2, toggles.Count);
        var policy = Assert.Single(toggles, t => t.Name == "DisableSearchBoxSuggestions");
        var legacy = Assert.Single(toggles, t => t.Name == "BingSearchEnabled");
        Assert.False(policy.IsOptional);
        Assert.True(legacy.IsOptional);
    }

    [Fact]
    public void BingSearch_Windows11_UsesPolicyToggleOnly()
    {
        var toggles = Preferences.BingSearch.BuildRegistryToggles(
            isWindows11OrGreater: true,
            isWindows10_2004OrGreater: true
        );

        var policy = Assert.Single(toggles);
        Assert.Equal("DisableSearchBoxSuggestions", policy.Name);
        Assert.False(policy.IsOptional);
    }

    [Fact]
    public void DisableNewsAndInterests_Windows10_TargetsEnableFeedsPolicyAndShellFeedsViewMode()
    {
        var items = SecurityAndPrivacy.DisableNewsAndInterests.BuildRegistryItems(
            isWindows11OrGreater: false
        );

        Assert.Equal(2, items.Length);
        var enableFeeds = Assert.Single(items, item => item.Name == "EnableFeeds");
        Assert.Equal(
            @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Feeds",
            enableFeeds.Path
        );
        Assert.Equal(0, Assert.IsType<int>(enableFeeds.Value));

        var viewMode = Assert.Single(items, item => item.Name == "ShellFeedsTaskbarViewMode");
        Assert.Equal(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Feeds", viewMode.Path);
        Assert.Equal(2, Assert.IsType<int>(viewMode.Value));

        Assert.DoesNotContain(items, item => item.Name == "AllowNewsAndInterests");
    }

    [Fact]
    public void DisableNewsAndInterests_Windows11_TargetsAllowNewsAndInterestsPolicyOnly()
    {
        var items = SecurityAndPrivacy.DisableNewsAndInterests.BuildRegistryItems(
            isWindows11OrGreater: true
        );

        var allowNews = Assert.Single(items);
        Assert.Equal(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", allowNews.Path);
        Assert.Equal("AllowNewsAndInterests", allowNews.Name);
        Assert.Equal(0, Assert.IsType<int>(allowNews.Value));
        Assert.DoesNotContain(items, item => item.Name == "ShellFeedsTaskbarViewMode");
        Assert.DoesNotContain(items, item => item.Name == "EnableFeeds");
    }

    [Fact]
    public void TaskbarWidgets_Windows11_TargetsTaskbarDaAndAllowNewsAndInterestsWithoutWin10EnableFeeds()
    {
        var toggles = Preferences.TaskbarWidgets.BuildRegistryToggles();

        Assert.Equal(2, toggles.Count);
        var taskbarDa = Assert.Single(toggles, t => t.Name == "TaskbarDa");
        Assert.Equal(
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            taskbarDa.Path
        );
        Assert.False(taskbarDa.IsOptional);

        var allowNews = Assert.Single(toggles, t => t.Name == "AllowNewsAndInterests");
        Assert.Equal(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", allowNews.Path);
        Assert.True(allowNews.IsOptional);

        Assert.DoesNotContain(toggles, t => t.Name == "EnableFeeds");
    }

    [Fact]
    public void DisableStoreOpenWith_TargetsBothHklmAndHkcuExplorerPolicyAndSetsGroupPolicy()
    {
        var optimization = new UserExperience.DisableStoreOpenWith();
        var items = GetDeclaredRegistryItems(optimization);

        Assert.Equal(2, items.Length);
        Assert.Contains(
            items,
            item =>
                item.Path.Equals(
                    @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer",
                    StringComparison.OrdinalIgnoreCase
                )
                && item.Name == "NoUseStoreOpenWith"
                && Equals(item.Value, 1)
        );
        Assert.Contains(
            items,
            item =>
                item.Path.Equals(
                    @"HKCU\SOFTWARE\Policies\Microsoft\Windows\Explorer",
                    StringComparison.OrdinalIgnoreCase
                )
                && item.Name == "NoUseStoreOpenWith"
                && Equals(item.Value, 1)
        );
        Assert.True(optimization.SetsGroupPolicy);
    }
}
