using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;

namespace Mist.CLI.Args;

public sealed record CliParseError(MistDiagnostic Descriptor, ImmutableArray<SlotValue> Arguments)
{
    public string Message => DiagnosticRenderer.Render(Descriptor, Arguments);
}

public sealed record CliParseResult(CliArguments? Arguments, IReadOnlyList<CliParseError> Errors, DiagnosticControls? Diagnostics = null, string? DiagnosticError = null);

public static class CliArgumentParser
{
    public static CliParseResult Parse(string[] args)
    {
        var controls = DiagnosticControlParser.Parse(args);
        var result = ParseCore([.. controls.Remaining], isBareInvocation: args.Length == 0);
        var command = result.Arguments?.Command ?? CliCommands.Default.Command;
        var mode = result.Arguments?.Mode ?? CompilerMode.Compile;
        var error = DiagnosticControlParser.ValidateCommand(controls, command, mode);
        return result with
        {
            Arguments = result.Arguments is { } arguments ? arguments with { Diagnostics = controls.Controls } : null,
            Diagnostics = controls.Controls,
            DiagnosticError = error,
        };
    }

    private static CliParseResult ParseCore(string[] args, bool isBareInvocation)
    {
        var positionalArgs = new List<string>();
        var errors = new List<CliParseError>();
        var backendId = "csharp";
        var outputDirectory = "";
        var binDirectory = "";
        var mode = CompilerMode.Compile;
        var quiet = false;
        var verbose = false;
        var generators = false;
        var pipeline = "standard";
        TargetPlatform? platform = null;
        string? runtimeIdentifier = null;

        for(var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if(arg == "--backend")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    backendId = value;
                }
            }
            else if(arg == "--output")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    outputDirectory = value;
                }
            }
            else if(arg == "--bin")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    binDirectory = value;
                }
            }
            else if(arg == "--mode")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    mode = value.ToLowerInvariant() switch
                    {
                        "compile" => CompilerMode.Compile,
                        "lex" => CompilerMode.Lex,
                        _ => CompilerMode.Compile,
                    };
                    if(value.ToLowerInvariant() is not ("compile" or "lex"))
                    {
                        errors.Add(new CliParseError(CommandDiagnostics.UnknownMode, [new NameValue(value)]));
                    }
                }
            }
            else if(arg is "--quiet" or "-q")
            {
                quiet = true;
            }
            else if(arg is "--verbose" or "-v")
            {
                verbose = true;
            }
            else if(arg == "--pipeline")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    pipeline = value.ToLowerInvariant();
                    if(pipeline != "standard")
                    {
                        errors.Add(new CliParseError(CommandDiagnostics.UnknownPipeline, [new NameValue(value)]));
                    }
                }
            }
            else if(arg == "--platform")
            {
                if(TryConsumeRequiredValue(args, ref i, errors, out var value))
                {
                    platform = value.ToLowerInvariant() switch
                    {
                        "windows" => TargetPlatform.Windows,
                        "linux" => TargetPlatform.Linux,
                        "macos" => TargetPlatform.MacOS,
                        _ => null,
                    };
                    if(platform is null)
                    {
                        errors.Add(new CliParseError(CommandDiagnostics.UnknownPlatform, [new NameValue(value)]));
                    }
                }
            }
            else if(arg == "--rid")
            {
                i++;
                if(i >= args.Length || string.IsNullOrWhiteSpace(args[i]))
                {
                    errors.Add(new CliParseError(CommandDiagnostics.MissingFlagValue, [new NameValue("--rid")]));
                }
                else
                {
                    runtimeIdentifier = args[i];
                }
            }
            else if(arg == "--generators")
            {
                generators = true;
            }
            else if(arg.StartsWith("--"))
            {
                errors.Add(new CliParseError(CommandDiagnostics.UnknownFlag, [new NameValue(arg)]));
            }
            else
            {
                positionalArgs.Add(arg);
            }
        }

        if(verbose && quiet)
        {
            errors.Add(new CliParseError(CommandDiagnostics.ConflictingVerbosity, []));
        }

        CliCommandDefinition? definition = null;
        string? inspectTypeName = null;

        if(positionalArgs.Count > 0)
        {
            definition = CliCommands.Find(positionalArgs[0]);
            if(definition is null)
            {
                definition = CliCommands.Default;
            }
            else
            {
                positionalArgs.RemoveAt(0);
                if(definition.Positionals == CliPositionals.TypeNameThenProject && positionalArgs.Count > 0)
                {
                    inspectTypeName = positionalArgs[0];
                    positionalArgs.RemoveAt(0);
                }
            }
        }

        if(definition is { AllowsLex: false } && mode == CompilerMode.Lex)
        {
            errors.Add(new CliParseError(CommandDiagnostics.LexCommandIncompatible, [new EnumValue(definition.Word)]));
        }

        var command = definition?.Command ?? CliCommand.None;
        if(generators && command != CliCommand.Clean)
        {
            errors.Add(new CliParseError(CommandDiagnostics.UnknownFlag, [new NameValue("--generators")]));
        }

        if(command == CliCommand.Clean && generators)
        {
            return errors.Count > 0 ? new CliParseResult(null, errors)
                : new CliParseResult(new CliArguments("", Command: command, Quiet: quiet, Generators: true), errors);
        }

        if(definition is null or { Positionals: CliPositionals.Ignored })
        {
            if(definition is null && errors.Count == 0 && !isBareInvocation)
            {
                errors.Add(new CliParseError(CommandDiagnostics.CommandOrProjectRequired, []));
            }

            if(errors.Count > 0)
            {
                return new CliParseResult(null, errors);
            }

            return new CliParseResult(
                new CliArguments("", Command: command),
                errors);
        }

        string? projectFolder = null;

        if(positionalArgs.Count > 1)
        {
            errors.Add(new CliParseError(CommandDiagnostics.MultipleProjectFolders, []));
        }
        else if(positionalArgs.Count == 1)
        {
            var arg = positionalArgs[0];

            if(File.Exists(arg))
            {
                errors.Add(new CliParseError(CommandDiagnostics.IndividualFileUnsupported, []));
            }
            else if(!Directory.Exists(arg))
            {
                errors.Add(new CliParseError(CommandDiagnostics.ProjectDirectoryMissing, [new PathValue(arg)]));
            }
            else
            {
                projectFolder = arg;
            }
        }
        else
        {
            projectFolder = Directory.GetCurrentDirectory();
        }

        if(errors.Count > 0)
        {
            return new CliParseResult(null, errors);
        }

        if(string.IsNullOrEmpty(outputDirectory))
        {
            outputDirectory = Path.Combine(projectFolder!, "out");
        }

        if(string.IsNullOrEmpty(binDirectory))
        {
            binDirectory = Path.Combine(projectFolder!, "bin");
        }

        return new CliParseResult(
            new CliArguments(projectFolder!, Command: command, backendId, outputDirectory, binDirectory, mode, quiet, verbose, inspectTypeName, pipeline, platform, runtimeIdentifier),
            errors);
    }

    private static bool TryConsumeRequiredValue(string[] args, ref int index, List<CliParseError> errors, out string value)
    {
        if(index + 1 >= args.Length)
        {
            errors.Add(new CliParseError(CommandDiagnostics.MissingFlagValue, [new NameValue(args[index])]));
            value = "";
            return false;
        }

        value = args[++index];
        return true;
    }
}