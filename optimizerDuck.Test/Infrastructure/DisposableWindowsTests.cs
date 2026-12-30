namespace optimizerDuck.Test.Infrastructure;

public class DisposableWindowsTests
{
    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData("true", "self-hosted", "Windows", false)]
    [InlineData("true", null, "Windows", false)]
    [InlineData(null, "github-hosted", "Windows", false)]
    [InlineData("true", "github-hosted", "Linux", false)]
    [InlineData("true", "github-hosted", "Windows", true)]
    public void IsHostedRunner_RequiresGitHubHostedWindows(
        string? actions,
        string? environment,
        string? os,
        bool expected
    )
    {
        Assert.Equal(expected, DisposableWindows.IsHostedRunner(actions, environment, os));
    }
}
