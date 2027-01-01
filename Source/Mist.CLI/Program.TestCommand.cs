using System.Diagnostics;
using Mist.CLI;
using Mist.CLI.Args;
using Mist.CLI.Output;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

internal partial class Program
{
    internal static int RunTestCommand(CliArguments cliArgs, DiagnosticOutput output)
    {
        var parseDiagnostics = new DiagnosticBag(output.Operation);
        var configuration = ProjectFileParser.ParseRoot(Path.GetFullPath(cliArgs.ProjectFolder), parseDiagnostics);
        output.Collect(parseDiagnostics.Admitted);
        if(configuration is null || parseDiagnostics.HasErrors)
        {
            return 1;
        }

        ICompilationProgressReporter reporter = cliArgs.Verbose
            ? new ConsoleProgressReporter(Console.Out)
            : NullProgressReporter.Instance;
        var totalStopwatch = Stopwatch.StartNew();
        var sourceFiles = DiscoverSourcesAndClean(LayoutOf(cliArgs), reporter, output);
        if(sourceFiles is null)
        {
            return 1;
        }

        return CompileThen(sourceFiles, cliArgs, output, reporter, totalStopwatch,
            _ => RunDotnetTest(Path.Combine(cliArgs.OutputDirectory, $"{configuration.Name}.csproj"), output),
            configuration);
    }

    private static int RunDotnetTest(string csprojPath, DiagnosticOutput output)
    {
        return ChildProcessRunner.Run(new ProcessStartInfo("dotnet", ["test", csprojPath]) { UseShellExecute = false }, output);
    }
}