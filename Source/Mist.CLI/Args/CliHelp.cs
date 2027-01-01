namespace Mist.CLI.Args;

public static class CliHelp
{
    public static void Write(TextWriter output)
    {
        output.WriteLine("The Mist programming language compiler");
        output.WriteLine();
        output.WriteLine("Usage: mist <command> [project-folder] [options]");
        output.WriteLine("       mist <project-folder> [options]");
        output.WriteLine();
        output.WriteLine($"A project folder by itself implies {CliCommands.DefaultWord}. Use 'mist {CliCommands.DefaultWord}' to build the current directory.");
        output.WriteLine("Build options require a command or project folder.");
        output.WriteLine();
        output.WriteLine("Commands:");
        foreach(var command in CliCommands.All)
        {
            output.WriteLine($"  {command.Usage,-18} {command.Description}");
        }

        output.WriteLine();
        output.WriteLine("Options:");
        output.WriteLine("  --generators       With clean, remove cached generators and runs");
        output.WriteLine("  --backend <id>     Backend to use (default: csharp)");
        output.WriteLine("  --output <dir>     Output directory for emitted files");
        output.WriteLine("  --bin <dir>        Binary output directory");
        output.WriteLine("  --mode <mode>      Compiler mode: compile, lex");
        output.WriteLine("  --pipeline <name>  Compilation pipeline (default and only value: standard)");
        output.WriteLine("  --platform <os>    Platform to compile for: windows, linux, macos (default: this machine)");
        output.WriteLine("  --rid <rid>        Runtime identifier whose native assets are deployed, e.g. linux-x64 (default: this machine)");
        output.WriteLine("  --diagnostic-format text|json  Diagnostic format (default: text)");
        output.WriteLine("  --diagnostic-file <path>       Write JSON to a file; keep text on stderr");
        output.WriteLine("  --warnings-as-errors [Number,...]  Promote all Promotable diagnostics or listed numbers");
        output.WriteLine("  --disable <Number,...>         Disable Optional rules");
        output.WriteLine("  --enable <Number,...>          Enable Optional rules");
        output.WriteLine("  --min-severity info|warning|error  Filter displayed diagnostics; errors remain visible");
        var diagnosticCommands = CliCommands.All.Where(command => command.AllowsDiagnosticControls).Select(command => command.Word).ToArray();
        output.WriteLine($"  Diagnostic controls apply to {string.Join(", ", diagnosticCommands[..^1])} and {diagnosticCommands[^1]}.");
        var otherCommands = CliCommands.All.Where(command => !command.AllowsDiagnosticControls).Select(command => command.Word);
        output.WriteLine($"  Lex mode accepts format, file and minimum severity; {string.Join("/", otherCommands)} accept none.");
        output.WriteLine("  --verbose, -v      Show detailed output");
        output.WriteLine("  --quiet, -q        Suppress progress output");
    }

}