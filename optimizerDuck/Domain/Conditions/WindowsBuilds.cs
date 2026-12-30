namespace optimizerDuck.Domain.Conditions;

internal static class WindowsBuilds
{
    public const int Windows10 = 10240;
    public const int Windows10_1803 = 17134;
    public const int Windows10_2004 = 19041;
    public const int Windows11 = 22000;
    public const int Windows11_22H2 = 22621;
    public const int Windows11_24H2 = 26100;
    public const int Windows11_26H1 = 28000;
    public const int Windows11_26H2 = 26300;

    // 26H1 ships on a separate hardware branch with a higher build number.
    internal static bool IsWindows11_26H2OrGreater(int build) =>
        build is >= Windows11_26H2 and not Windows11_26H1;
}
