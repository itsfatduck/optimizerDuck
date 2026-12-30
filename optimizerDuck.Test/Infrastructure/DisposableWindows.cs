namespace optimizerDuck.Test.Infrastructure;

internal static class DisposableWindows
{
    internal static void Require()
    {
        if (
            !IsHostedRunner(
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
                Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT"),
                Environment.GetEnvironmentVariable("RUNNER_OS")
            )
        )
            Assert.Skip(
                "This test can change Windows state and requires a GitHub-hosted Windows runner."
            );
    }

    internal static bool IsHostedRunner(string? actions, string? environment, string? os) =>
        actions == "true" && environment == "github-hosted" && os == "Windows";
}
