using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Optimizations.Models.Power;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Infrastructure;

namespace optimizerDuck.Test.Services;

public class PowerPlanIntegrationTests
{
    private const string ProcessorGroup = "54533251-82be-4824-96c1-47b60b740d00";
    private const string MaximumProcessorState = "bc5038f7-23e0-4960-96da-33abaf5935ec";

    [Fact]
    public void ListSchemes_ContainsActiveScheme()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);

        var schemes = service.ListSchemes();
        var activeId = service.GetActiveSchemeId();

        Assert.NotNull(activeId);
        Assert.NotEmpty(schemes);
        Assert.Contains(schemes, s => s.Id == activeId.Value && s.IsActive);
        Assert.All(schemes, s => Assert.False(string.IsNullOrWhiteSpace(s.Name)));
    }

    [Fact]
    public void GetScheme_ActiveScheme_ReturnsMetadata()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        var activeId = service.GetActiveSchemeId();
        Assert.NotNull(activeId);

        var scheme = service.GetScheme(activeId.Value);

        Assert.NotNull(scheme);
        Assert.Equal(activeId.Value, scheme.Id);
        Assert.True(scheme.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(scheme.Name));
    }

    [Fact]
    public void GetScheme_UnknownGuid_ReturnsNull()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);

        Assert.Null(service.GetScheme(Guid.NewGuid()));
        Assert.False(service.SchemeExists(Guid.NewGuid()));
    }

    [Fact]
    public void ListGroupsAndSettings_ActiveScheme_HasEntries()
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        var activeId = service.GetActiveSchemeId();
        Assert.NotNull(activeId);

        var groups = service.ListGroups(activeId.Value);

        Assert.NotEmpty(groups);
        var first = groups[0];
        var settings = service.ListSettings(activeId.Value, first.Id);
        Assert.NotNull(settings);
    }

    /// <summary>
    ///     Pins the range-vs-indexed decision against real powrprof metadata. Maximum processor
    ///     state is a range (0-100); System cooling policy is an indexed list. Both live in
    ///     SUB_PROCESSOR, which every Windows 10/11 installation exposes.
    /// </summary>
    [Theory]
    [InlineData(ProcessorGroup, MaximumProcessorState, PowerValueKind.Range)]
    [InlineData(ProcessorGroup, "94d3a615-a899-4ac5-ae2b-e4d8f634367f", PowerValueKind.Indexed)]
    public void GetSetting_KnownRangeAndIndexedSettings_ReportDocumentedKind(
        string subgroupId,
        string settingId,
        PowerValueKind expectedKind
    )
    {
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        var activeId = service.GetActiveSchemeId();
        Assert.NotNull(activeId);

        var setting = service.GetSetting(
            activeId.Value,
            Guid.Parse(subgroupId),
            Guid.Parse(settingId)
        );

        Assert.NotNull(setting);
        Assert.Equal(expectedKind, setting.Kind);

        if (expectedKind == PowerValueKind.Range)
        {
            Assert.NotNull(setting.MinValue);
            Assert.NotNull(setting.MaxValue);
            Assert.NotNull(setting.Increment);
        }
        else
        {
            Assert.NotNull(setting.PossibleValues);
            Assert.NotEmpty(setting.PossibleValues!);
        }
    }

    [Fact]
    public void SettingValue_RoundTrip_RestoresExactValues()
    {
        WithInactiveCopy(
            (service, id) =>
            {
                var original = ReadProcessorLimits(service, id);
                var changed = (original.Ac == 99 ? 98u : 99u, original.Dc == 96 ? 95u : 96u);

                WriteAndVerify(original, original);
                WriteAndVerify(original, changed);
                WriteAndVerify(changed, original);

                void WriteAndVerify((uint Ac, uint Dc) previous, (uint Ac, uint Dc) next)
                {
                    var write = service.SetSetting(
                        id,
                        Guid.Parse(ProcessorGroup),
                        Guid.Parse(MaximumProcessorState),
                        next.Ac,
                        next.Dc,
                        NullLogger.Instance
                    );
                    Assert.True(write.Result.Ok, write.Result.Error);
                    Assert.Equal(previous.Ac, write.PreviousAcValue);
                    Assert.Equal(previous.Dc, write.PreviousDcValue);
                    Assert.Equal(next, ReadProcessorLimits(service, id));
                }
            }
        );
    }

    [Fact]
    public void DeleteScheme_ActiveScheme_Refused()
    {
        var id = Guid.NewGuid();
        var service = new ActiveSchemeReader(id);

        var result = service.DeleteScheme(id, NullLogger.Instance);

        Assert.False(result.Ok);
        Assert.Contains("Refusing to delete the active power plan", result.Error);
    }

    [Fact]
    public void DuplicateAndDelete_Lifecycle_RoundTrips()
    {
        WithInactiveCopy(
            (service, id) =>
            {
                var rename = service.SetSchemeName(id, "optimizerDuck test plan");
                Assert.True(rename.Ok, rename.Error);
                var renamed = service.GetScheme(id);
                Assert.Equal("optimizerDuck test plan", renamed?.Name);

                var describe = service.SetSchemeDescription(id, "test description");
                Assert.True(describe.Ok, describe.Error);
                Assert.Equal("test description", service.GetSchemeDescription(id));
            }
        );
    }

    private static void WithInactiveCopy(Action<PowerPlanService, Guid> test)
    {
        DisposableWindows.Require();
        var service = new PowerPlanService(NullLogger<PowerPlanService>.Instance);
        var before = service.ListSchemes().OrderBy(s => s.Id).ToArray();
        var active = Assert.Single(before, s => s.IsActive);
        var limits = ReadProcessorLimits(service, active.Id);

        var duplicate = service.DuplicateScheme(active.Id, NullLogger.Instance);
        Assert.True(duplicate.Result.Ok, duplicate.Result.Error);
        Assert.NotNull(duplicate.SchemeId);
        var id = duplicate.SchemeId.Value;
        Assert.DoesNotContain(before, s => s.Id == id);
        try
        {
            Assert.True(service.SchemeExists(id));
            Assert.Equal(active.Id, service.GetActiveSchemeId());
            test(service, id);
        }
        finally
        {
            var deleted = service.DeleteScheme(id, NullLogger.Instance);
            Assert.True(deleted.Ok, deleted.Error);
            Assert.False(service.SchemeExists(id));
            Assert.Equal(before, service.ListSchemes().OrderBy(s => s.Id).ToArray());
            Assert.Equal(limits, ReadProcessorLimits(service, active.Id));
        }
    }

    private static (uint Ac, uint Dc) ReadProcessorLimits(PowerPlanService service, Guid id)
    {
        var group = Guid.Parse(ProcessorGroup);
        var setting = Guid.Parse(MaximumProcessorState);
        var ac = service.GetSettingValue(id, group, setting, PowerSource.Ac);
        var dc = service.GetSettingValue(id, group, setting, PowerSource.Dc);
        Assert.NotNull(ac);
        Assert.NotNull(dc);
        return (ac.Value, dc.Value);
    }

    private sealed class ActiveSchemeReader(Guid id)
        : PowerPlanService(NullLogger<PowerPlanService>.Instance)
    {
        public override Guid? GetActiveSchemeId() => id;
    }
}
