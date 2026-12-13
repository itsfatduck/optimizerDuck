using System.Runtime.CompilerServices;
using optimizerDuck.Common.Helpers;

[assembly: AssemblyFixture(typeof(optimizerDuck.Test.Infrastructure.TestAppDataFixture))]

namespace optimizerDuck.Test.Infrastructure;

/// <summary>Owns the temporary application data for this test host.</summary>
public sealed class TestAppDataFixture : IDisposable
{
    internal static string RootPath { get; } =
        Path.Combine(Path.GetTempPath(), $"optimizerDuck.Test-{Guid.NewGuid():N}");

    // Discovery can run without constructing an assembly fixture. Bind the path before either
    // discovery or execution can access a store, and create directories only when used.
    [ModuleInitializer]
    internal static void Initialize() => Shared.RootDirectory = RootPath;

    public void Dispose()
    {
        if (Directory.Exists(RootPath))
            Directory.Delete(RootPath, recursive: true);
    }
}
