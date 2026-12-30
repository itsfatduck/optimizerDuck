namespace optimizerDuck.Domain.Configuration;

public enum ThemePreference
{
    FollowWindows,
    Dark,
    Light,
    HighContrast,
}

public enum AccentMode
{
    OptimizerDuck,
    Windows,
    Blue,
}

public enum MotionMode
{
    FollowWindows,
    On,
    Off,
}

/// <summary>
///     Application settings that can be persisted to disk.
/// </summary>
public sealed class AppSettings
{
    public AppOptions App { get; set; } = new();

    public OptimizeOptions Optimize { get; set; } = new();

    public BloatwareOptions Bloatware { get; set; } = new();

    public sealed class AppOptions
    {
        /// <summary>
        ///     The UI language code (e.g., "en-US").
        /// </summary>
        public string Language { get; set; } = "en-US";

        public ThemePreference Theme { get; set; } = ThemePreference.FollowWindows;

        public AccentMode Accent { get; set; } = AccentMode.OptimizerDuck;

        public MotionMode Motion { get; set; } = MotionMode.FollowWindows;

        public bool LegalAccepted { get; set; } = false;
    }

    public sealed class OptimizeOptions
    {
        public int ShellTimeoutMs { get; set; } = 120000;

        /// <summary>
        ///     Whether to show the success snackbar after applying an optimization.
        /// </summary>
        public bool ShowCompletionNotification { get; set; } = false;

        /// <summary>
        ///     Whether smooth scrolling is enabled globally.
        /// </summary>
        public bool SmoothScrolling { get; set; } = false;
    }

    public sealed class BloatwareOptions
    {
        /// <summary>
        ///     Whether to remove provisioned AppX packages.
        /// </summary>
        public bool RemoveProvisioned { get; set; } = true;
    }
}
