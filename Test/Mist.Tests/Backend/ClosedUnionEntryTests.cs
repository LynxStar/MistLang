using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Closing <c>T</c> with an optional flattens <c>T | bool</c>, so the carrier has an entry for the present type and
/// none for the optional, and a test of T goes through the entry that exists.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosedUnionEntryTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATestOfTheParameterGoesThroughTheEntryOfItsPresentType(bool optional)
    {
        var integer = built.Type("Int32");
        var absent = built.Type("Void");
        IMistType[] constituents = optional ? [integer, built.Type("Boolean"), absent] : [integer, built.Type("Boolean")];

        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [optional ? new UnionType([integer, absent]) : integer]));

        Assert.Equal("AsInt32OrNull", BodyEmitter.TestedEntry(open, new UnionType(constituents)));
        Assert.Equal("AsBooleanOrNull", BodyEmitter.TestedEntry(built.Type("Boolean"), new UnionType(constituents)));
    }
}