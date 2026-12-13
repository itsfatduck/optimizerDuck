namespace optimizerDuck.Domain.Optimizations.Models.Services;

internal static class StartMenuWebSearchRegistry
{
    // Shared user preference; the Explorer and machine policies have different scopes.
    internal static readonly RegistryItem LegacyPreferenceOff = new(
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search",
        "BingSearchEnabled",
        0
    );
}
