namespace Mist.CLI.Steering;

public enum ManagedBlockOutcome
{
    Created,
    Appended,
    Replaced,
    Unchanged,
    Malformed,
}

public sealed record ManagedBlockMerge(ManagedBlockOutcome Outcome, string Text, string? Error);

public static class ManagedBlock
{
    public const string BeginMarker = "<!-- BEGIN MIST-MANAGED: written by `mist steering`; edits inside are overwritten -->";
    public const string EndMarker = "<!-- END MIST-MANAGED -->";

    private const string BeginPrefix = "<!-- BEGIN MIST-MANAGED";
    private const string EndPrefix = "<!-- END MIST-MANAGED";
    private const string CommentClose = "-->";

    public static ManagedBlockMerge Merge(string? existing, string body)
    {
        if(existing is null)
        {
            return new(ManagedBlockOutcome.Created, Render(body, "\n") + "\n", null);
        }

        var text = existing.AsSpan();
        var beginLine = default(Range);
        var endLine = default(Range);
        var beginCount = 0;
        var endCount = 0;
        foreach(var lineRange in text.Split('\n'))
        {
            var line = text[lineRange].TrimStart();
            if(line.StartsWith(BeginPrefix, StringComparison.Ordinal))
            {
                beginLine = lineRange;
                beginCount++;
            }
            else if(line.StartsWith(EndPrefix, StringComparison.Ordinal))
            {
                endLine = lineRange;
                endCount++;
            }
        }

        if(beginCount == 0 && endCount == 0)
        {
            var newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var block = Render(body, newline) + newline;
            var appended = string.IsNullOrWhiteSpace(existing) ? block : existing.TrimEnd() + newline + newline + block;
            return new(ManagedBlockOutcome.Appended, appended, null);
        }

        // Ambiguous fences risk deleting user text, so merging refuses them.
        if(beginCount != 1 || endCount != 1 || beginLine.Start.GetOffset(text.Length) > endLine.Start.GetOffset(text.Length))
        {
            return new(
                ManagedBlockOutcome.Malformed,
                existing,
                $"found {beginCount} BEGIN and {endCount} END MIST-MANAGED markers; expected one of each, BEGIN first");
        }

        var beginText = text[beginLine];
        var endCommentClose = text[endLine].IndexOf(CommentClose, StringComparison.Ordinal);
        if(endCommentClose < 0 || !beginText.Contains(CommentClose, StringComparison.Ordinal))
        {
            return new(ManagedBlockOutcome.Malformed, existing, "expected each MIST-MANAGED marker to close on the line where it starts");
        }

        var blockStart = beginLine.Start.GetOffset(text.Length) + (beginText.Length - beginText.TrimStart().Length);
        var blockEnd = endLine.Start.GetOffset(text.Length) + endCommentClose + CommentClose.Length;
        var blockNewline = beginText[^1] == '\r' ? "\r\n" : "\n";
        var merged = string.Concat(text[..blockStart], Render(body, blockNewline), text[blockEnd..]);
        var outcome = merged == existing ? ManagedBlockOutcome.Unchanged : ManagedBlockOutcome.Replaced;
        return new(outcome, merged, null);
    }

    public static bool ImportsAgentsMd(string text)
    {
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(token => token is "@AGENTS.md" or "@./AGENTS.md");
    }

    private static string Render(string body, string newline)
    {
        return BeginMarker + newline + body.Trim().ReplaceLineEndings(newline) + newline + EndMarker;
    }
}