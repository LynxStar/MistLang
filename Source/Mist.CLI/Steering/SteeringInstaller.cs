using System.Text;
using Mist.Common.Diagnostics;

namespace Mist.CLI.Steering;

/// <param name="Removed">Paths of previously-installed managed files that were deleted.</param>
/// <param name="SkippedUserFiles">Paths of unmarked files left in the reference directory.</param>
public sealed record SteeringInstallResult(
    bool Succeeded,
    Admission? FailureDiagnostic,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Installed,
    IReadOnlyList<string> SkippedUserFiles,
    IReadOnlyList<InstructionFileUpdate> InstructionFiles,
    bool ClaudeMdAbsent)
{
    private static readonly IReadOnlyList<string> Empty = [];

    public string? Error => FailureDiagnostic?.Occurrence.Message;

    public static SteeringInstallResult Failure(Admission error)
    {
        return new(false, error, Empty, Empty, Empty, [], false);
    }
}

public sealed record InstructionFileUpdate(string Path, ManagedBlockOutcome Outcome);

/// <summary>
/// Installs the Mist agent references bundled alongside the compiler binary into a
/// project's <c>.mist/agents/</c> directory, and points the project's AGENTS.md at them.
///
/// <para>
/// The installation is idempotent and user-safe. Every bundled reference file carries a
/// sentinel marker (<see cref="ManagedMarker"/>). On each run the installer:
/// </para>
/// <list type="number">
///   <item>Merges the bundled block into AGENTS.md, and into CLAUDE.md when one exists that does
///   not import AGENTS.md, through <see cref="ManagedBlock"/>. A broken fence in either fails the
///   run before anything is written.</item>
///   <item>Deletes every <c>*.md</c> in the reference directory, and in the <c>.kiro/steering/</c>
///   directory earlier versions installed into, that contains the marker.</item>
///   <item>Copies the current bundled set in fresh, except a bundled file whose name an
///   unmarked file already holds.</item>
/// </list>
/// <para>
/// Files that do not contain the marker — the user's own — are never touched, even when one
/// shares a bundled file's name. Running the command repeatedly converges to exactly the bundled
/// set plus whatever the user authored.
/// </para>
/// </summary>
public static class SteeringInstaller
{
    /// <summary>
    /// Must match the marker embedded in the distributed <c>mist-*.md</c> files.
    /// </summary>
    public const string ManagedMarker = "MIST-MANAGED-STEERING";

    public const string BlockTemplateFileName = "agents-block.md";

    private static Encoding Utf8WithoutPreamble { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Match UTF-32 before UTF-16 because the little-endian preambles share a prefix.
    private static Encoding[] InstructionEncodings { get; } =
    [
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
        new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
    ];

    public static string ReferenceDirectory(string projectFolder)
    {
        return Path.Combine(projectFolder, ".mist", "agents");
    }

    public static SteeringInstallResult Install(string projectFolder)
    {
        return InstallFrom(projectFolder, Path.Combine(AppContext.BaseDirectory, "Steering"));
    }

    public static SteeringInstallResult InstallFrom(string projectFolder, string sourceRoot)
    {
        string[] bundledFiles;
        try
        {
            bundledFiles = Directory.Exists(sourceRoot)
                ? Directory.GetFiles(sourceRoot, "mist-*.md", SearchOption.TopDirectoryOnly)
                : [];
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringBundleReadFailed, new FileOnly(sourceRoot), new PathValue(sourceRoot), new TextValue(ex.Message)));
        }

        if(bundledFiles.Length == 0)
        {
            return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringBundleMissing, new FileOnly(sourceRoot), new PathValue(sourceRoot)));
        }

        Array.Sort(bundledFiles, StringComparer.Ordinal);

        var templatePath = Path.Combine(sourceRoot, BlockTemplateFileName);
        string blockBody;
        try
        {
            blockBody = File.ReadAllText(templatePath);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringBlockReadFailed, new FileOnly(templatePath), new PathValue(templatePath), new TextValue(ex.Message)));
        }

        var agentsPath = Path.Combine(projectFolder, "AGENTS.md");
        var claudePath = Path.Combine(projectFolder, "CLAUDE.md");
        var merges = new List<(string Path, Encoding Encoding, ManagedBlockMerge Merge)>();
        bool claudeMdAbsent;
        try
        {
            var (agentsText, agentsEncoding) = File.Exists(agentsPath)
                ? ReadInstructions(agentsPath)
                : (null, Utf8WithoutPreamble);
            merges.Add((agentsPath, agentsEncoding, ManagedBlock.Merge(agentsText, blockBody)));

            claudeMdAbsent = !File.Exists(claudePath);
            if(!claudeMdAbsent)
            {
                var (claudeText, claudeEncoding) = ReadInstructions(claudePath);
                if(!ManagedBlock.ImportsAgentsMd(claudeText))
                {
                    merges.Add((claudePath, claudeEncoding, ManagedBlock.Merge(claudeText, blockBody)));
                }
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringInstructionsReadFailed, new ProjectLocation(Path.Combine(projectFolder, "mist.toml"), null), new TextValue(ex.Message)));
        }

        foreach(var (path, _, merge) in merges)
        {
            if(merge.Outcome == ManagedBlockOutcome.Malformed)
            {
                return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringMarkersMalformed, new FileOnly(path), new PathValue(path), new NameValue(merge.Error!)));
            }
        }

        var referenceDir = ReferenceDirectory(projectFolder);
        try
        {
            _ = Directory.CreateDirectory(referenceDir);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringDirectoryCreateFailed, new FileOnly(referenceDir), new PathValue(referenceDir), new TextValue(ex.Message)));
        }

        var removed = new List<string>();
        var skippedUserFiles = new List<string>();
        var error = RemoveManagedFiles(referenceDir, removed, skippedUserFiles);
        if(error is not null)
        {
            return SteeringInstallResult.Failure(error.Value);
        }

        var legacyDir = Path.Combine(projectFolder, ".kiro", "steering");
        if(Directory.Exists(legacyDir))
        {
            error = RemoveManagedFiles(legacyDir, removed, []);
            if(error is not null)
            {
                return SteeringInstallResult.Failure(error.Value);
            }
        }

        var installed = new List<string>();
        foreach(var source in bundledFiles)
        {
            var destination = Path.Combine(referenceDir, Path.GetFileName(source));

            // Every marked file is gone by now, so anything still holding a bundled name is an
            // unmarked user file, already listed in skippedUserFiles.
            if(File.Exists(destination))
            {
                continue;
            }

            try
            {
                File.Copy(source, destination, overwrite: false);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringFileInstallFailed, new FileOnly(destination), new NameValue(Path.GetFileName(source)), new TextValue(ex.Message)));
            }

            installed.Add(destination);
        }

        var instructionFiles = new List<InstructionFileUpdate>();
        foreach(var (path, encoding, merge) in merges)
        {
            if(merge.Outcome != ManagedBlockOutcome.Unchanged)
            {
                try
                {
                    File.WriteAllText(path, merge.Text, encoding);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    return SteeringInstallResult.Failure(MakeFailure(CommandDiagnostics.SteeringInstructionsWriteFailed, new FileOnly(path), new PathValue(path), new TextValue(ex.Message)));
                }
            }

            instructionFiles.Add(new InstructionFileUpdate(path, merge.Outcome));
        }

        return new SteeringInstallResult(true, null, removed, installed, skippedUserFiles, instructionFiles, claudeMdAbsent);
    }

    private static (string Text, Encoding Encoding) ReadInstructions(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var encoding = InstructionEncodings.FirstOrDefault(candidate => bytes.AsSpan().StartsWith(candidate.Preamble)) ?? Utf8WithoutPreamble;
        return (encoding.GetString(bytes.AsSpan(encoding.Preamble.Length)), encoding);
    }

    private static Admission MakeFailure(MistDiagnostic descriptor, Location location, params ReadOnlySpan<SlotValue> arguments)
    {
        return DiagnosticFactory.Create(descriptor, location, PipelineStage.Driver, arguments);
    }

    private static Admission? RemoveManagedFiles(string directory, List<string> removed, List<string> skippedUserFiles)
    {
        // We identify managed files by the embedded marker rather than by name, so files renamed
        // or dropped between versions are still cleaned up — and user-authored files are left alone.
        string[] existing;
        try
        {
            existing = Directory.GetFiles(directory, "*.md", SearchOption.TopDirectoryOnly);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return MakeFailure(CommandDiagnostics.SteeringFilesEnumerateFailed, new FileOnly(directory), new PathValue(directory), new TextValue(ex.Message));
        }

        Array.Sort(existing, StringComparer.Ordinal);

        foreach(var path in existing)
        {
            bool isManaged;
            try
            {
                isManaged = File.ReadAllText(path).Contains(ManagedMarker, StringComparison.Ordinal);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                return MakeFailure(CommandDiagnostics.SteeringFileReadFailed, new FileOnly(path), new PathValue(path), new TextValue(ex.Message));
            }

            if(isManaged)
            {
                try
                {
                    File.Delete(path);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    return MakeFailure(CommandDiagnostics.SteeringFileRemoveFailed, new FileOnly(path), new PathValue(path), new TextValue(ex.Message));
                }

                removed.Add(path);
            }
            else
            {
                skippedUserFiles.Add(path);
            }
        }

        return null;
    }
}