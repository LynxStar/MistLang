using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;

namespace Mist.ProgramAnalysis.Content;

internal enum DefaultKind
{
    Zero,
    Text,
    Tuple,
    Enumeration,
    Instance,
    Unsupported,
}

internal sealed record DefaultValue(IMistType Type, DefaultKind Kind, ImmutableArray<DefaultFill> Fills = default)
{
    public bool BypassConstructor { get; init; }
}

internal sealed record DefaultFill(object Member, IMistType Type, DefaultValue? Value, DefaultValueEntry? Entry);