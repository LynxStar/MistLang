using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

internal sealed class OriginReader : IOriginReader
{
    public static readonly OriginReader Instance = new();

    private OriginReader()
    {
    }

    public OriginForm FormOf(NodeOrigin origin)
    {
        return origin switch
        {
            ParsedOrigin => OriginForm.Parsed,
            TestOrigin => OriginForm.Test,
            SyntheticOrigin => OriginForm.Synthetic,
            _ => OriginForm.Unknown,
        };
    }

    public ISourceFile SourceOf(NodeOrigin parsed)
    {
        return new SourceIdentity(((ParsedOrigin)parsed).Source);
    }

    public NodeOrigin? ParentOf(NodeOrigin synthetic)
    {
        return ((SyntheticOrigin)synthetic).DerivedFrom;
    }

    public string ReasonOf(NodeOrigin synthetic)
    {
        return ((SyntheticOrigin)synthetic).Reason;
    }
}