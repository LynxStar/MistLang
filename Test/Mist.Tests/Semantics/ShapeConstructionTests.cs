using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ShapeConstructionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("int | string", 0, true)]
    [InlineData("int | string", 1, false)]
    [InlineData("int?", 0, true)]
    [InlineData("int?", 1, true)]
    [InlineData("int?", 2, false)]
    [InlineData("string?", 0, false)]
    [InlineData("string?", 1, false)]
    [InlineData("T | string", 1, true)]
    [InlineData("(int, string)", 0, false)]
    [InlineData("(int, string)", 2, false)]
    [InlineData("(int, unresolved)", 2, true)]
    [InlineData("(int,)", 1, true)]
    [InlineData("(int,)", 2, false)]
    [InlineData("int", 1, true)]
    public void AShapeIsConstructedOnlyFromWhatItHolds(string shape, int arguments, bool expected)
    {
        IMistType integer = HandBuiltModel.Struct("Int32");
        IMistType text = built.Type("String");
        IMistType absent = built.Type("Void");
        var type = shape switch
        {
            "int | string" => built.Interner.GetOrCreateUnionType([integer, text]),
            "int?" => built.Interner.GetOrCreateUnionType([integer, absent]),
            "string?" => built.Interner.GetOrCreateUnionType([text, absent]),
            "T | string" => built.Interner.GetOrCreateUnionType([new TypeParameter("T", 0, new Scope(null), null), text]),
            "(int, string)" => new TupleType([integer, text]),
            "(int, unresolved)" => new TupleType([integer, ErrorType.Instance]),
            "(int,)" => new TupleType([integer]),
            _ => integer,
        };

        Assert.Equal(expected, ShapeConstruction.Admits(type, [.. Enumerable.Range(0, arguments).Select(_ => HandBuiltModel.Literal(integer))], built.Interner));
    }
}