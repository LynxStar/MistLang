using Mist.Common.Diagnostics;
using Mist.Common.Source;

namespace Mist.Lexing;

/// <summary>
/// Places a Storm runtime entry, which carries only a line and a column, as a point in the text
/// it was lexed or parsed from. The offset is recovered the way Storm counts: a line ends at a
/// line feed and nothing else, so the point lands on the character Storm meant even in a file
/// with carriage returns.
/// </summary>
internal static class StormEntryLocation
{
    public static Location Of(SourceText source, string? entryPath, int line, int column)
    {
        var offset = StormLexerBridge.Offset(source.Path, source.Contents, entryPath, line, column);
        return Create(source, entryPath ?? source.Path, offset);
    }

    public static Location Create(SourceText source, string path, int? offset)
    {
        return offset is int position ? new SourcePoint(new SourceIdentity(source), position) : new FileOnly(path);
    }
}