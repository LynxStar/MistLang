using System.Collections.Frozen;
using System.Collections.Immutable;
using Mist.CLI.Args;
using Mist.CLI.Output;

namespace Mist.CLI;

internal enum CliPositionals
{
    Project,
    TypeNameThenProject,
    Ignored,
}

internal sealed record CliCommandDefinition(
    CliCommand Command,
    string Word,
    string Description,
    Func<CliArguments, DiagnosticOutput, int> Execute,
    CliPositionals Positionals = CliPositionals.Project,
    bool AllowsLex = true,
    bool AllowsDiagnosticControls = true)
{
    public string Usage => Positionals == CliPositionals.TypeNameThenProject ? $"{Word} <TypeName>" : Word;
}

internal static class CliCommands
{
    public const string DefaultWord = "build";
    public const string VersionText = "mist 0.318.0";

    public static ImmutableArray<CliCommandDefinition> All { get; } =
    [
        new(CliCommand.Build, DefaultWord, "Compile the project", Program.RunBuildPipeline),
        new(CliCommand.Run, "run", "Compile and execute the project", Program.RunRunCommand, AllowsLex: false),
        new(CliCommand.Test, "test", "Compile and run tests", Program.RunTestCommand, AllowsLex: false),
        new(CliCommand.Steering, "steering", "Install Mist steering files", Program.RunSteeringCommand, AllowsDiagnosticControls: false),
        new(CliCommand.Inspect, "inspect", "Inspect a CLR type's projected and hidden members", Program.RunInspectCommand, CliPositionals.TypeNameThenProject),
        new(CliCommand.Restore, "restore", "Resolve packages, framework references and C# project references without building", Program.RunRestoreCommand),
        new(CliCommand.Clean, "clean", "Remove project outputs or the generator cache", Program.RunCleanCommand),
        new(CliCommand.Version, "version", "Print the compiler version", static (_, _) => Program.RunVersionCommand(), CliPositionals.Ignored, AllowsDiagnosticControls: false),
    ];

    private static FrozenDictionary<string, CliCommandDefinition> ByWord { get; } = All.ToFrozenDictionary(command => command.Word, StringComparer.Ordinal);
    private static FrozenDictionary<CliCommand, CliCommandDefinition> ByCommand { get; } = All.ToFrozenDictionary(command => command.Command);

    public static CliCommandDefinition Default => ByWord[DefaultWord];

    public static CliCommandDefinition? Find(string word)
    {
        return ByWord.GetValueOrDefault(word);
    }

    public static CliCommandDefinition? Find(CliCommand command)
    {
        return ByCommand.GetValueOrDefault(command);
    }
}