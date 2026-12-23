using System.Reflection;

namespace AzerothAICompanion.Tests;

internal static class TestRepository
{
    // Test output is deliberately outside the source checkout; do not infer source paths from bin depth.
    internal static string Root { get; } = Path.GetFullPath(typeof(TestRepository).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(item => item.Key == "RepositoryRoot").Value!);
}
