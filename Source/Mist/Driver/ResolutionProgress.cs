using Mist.Driver.Contracts;

namespace Mist.Driver;

internal enum ResolutionStage { Skip, Quiet, Verbose }

internal static class ResolutionProgress
{
    internal static ResolutionStage Stage(bool hasPackages, bool hasFrameworks, bool verbose)
    {
        if(!hasPackages && !hasFrameworks)
        {
            return ResolutionStage.Skip;
        }

        return verbose ? ResolutionStage.Verbose : ResolutionStage.Quiet;
    }

    internal static IReadOnlyList<string> Details(
        PackageResolutionResult packages, FrameworkResolutionResult frameworks, string targetFramework, TimeSpan? elapsed)
    {
        var details = new List<string>();
        foreach(var package in packages.Resolved)
        {
            details.Add($"Restored {package.Name} {package.Version} ({package.SelectedTfm})");
        }

        foreach(var framework in frameworks.Resolved)
        {
            details.Add($"Resolved {framework.Name} {framework.Version}");
        }

        foreach(var package in packages.Resolved.Where(package => package.AssemblyCount == 0))
        {
            details.Add($"{package.Name} contributed no assemblies for {targetFramework}");
        }

        if(elapsed is { } duration)
        {
            details.Add($"{(int)duration.TotalMilliseconds} ms");
        }

        details.Add($"{packages.Resolved.Length + frameworks.Resolved.Length} succeeded, {packages.FailureCount + frameworks.FailureCount} failed");
        return details;
    }
}