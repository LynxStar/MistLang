using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TupleClosingTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType animal = HandBuiltModel.Class("Animal");
    private readonly ClassType dog;
    private readonly ClassType root = new("Object", "System", new Scope(null), null, null);
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);
    private readonly ClassType sized = HandBuiltModel.Class("Vec");
    private readonly ClassType list = HandBuiltModel.Class("Bag");

    public TupleClosingTests()
    {
        dog = HandBuiltModel.Class("Dog", animal);
        sized.TypeParametersList.Add(new TypeParameter("N", 0, sized.Scope, sized) { IsDependent = true, Domain = (MistType)h.Int });
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
    }

    [Theory]
    [InlineData("object", "string")]
    [InlineData("unknown", "string")]
    [InlineData("animal", "dog")]
    [InlineData("dog", "animal")]
    [InlineData("int", "long")]
    [InlineData("int", "optional int")]
    [InlineData("optional int", "int")]
    [InlineData("int or string", "int")]
    [InlineData("int or string", "unknown")]
    [InlineData("nested object", "nested string")]
    [InlineData("list of int", "list of unknown")]
    [InlineData("sized 3", "object")]
    [InlineData("function", "object")]
    public void ATupleOfAnotherElement_NeverMatches(string held, string tested)
    {
        Assert.Equal("MIST0193", Finding(Pair(held), Pair(tested)));
    }

    [Theory]
    [InlineData("object", "unknown")]
    [InlineData("unknown", "object")]
    [InlineData("string", "optional string")]
    [InlineData("optional string", "string")]
    [InlineData("list of unknown", "object")]
    [InlineData("sized 3", "sized unknown")]
    [InlineData("sized unknown", "sized 3")]
    [InlineData("pure function", "function")]
    [InlineData("object", "open")]
    [InlineData("open", "object")]
    [InlineData("list of a spread", "list of int")]
    public void ATupleDotNetMayGiveTheSameType_IsAdmitted(string held, string tested)
    {
        Assert.Null(Finding(Pair(held), Pair(tested)));
    }

    [Fact]
    public void ATupleThatSpreadsAPack_MayHaveAnyWidth()
    {
        var spread = new TupleType([new SpreadType(open)]);

        Assert.Null(Finding(spread, Pair("string")));
        Assert.Null(Finding(Pair("string"), spread));
    }

    [Fact]
    public void ATupleInAUnion_IsComparedWithTheConstituentItEntersThrough()
    {
        var constituent = Pair("object");

        Assert.Equal("MIST0193", Finding(new UnionType([constituent, h.String]), Pair("string"), constituent));
        Assert.Null(Finding(new UnionType([constituent, h.String]), Pair("unknown"), constituent));
    }

    private string? Finding(IMistType input, IMistType tested, IMistType? constituent = null)
    {
        return PatternAnalyzer.TypeFinding(new TypeTestPattern(HandBuiltModel.Node(), tested, null, constituent), input, h.Built.Interner)?.Number.Value;
    }

    private IMistType Pair(string element)
    {
        return h.Built.Interner.GetOrCreateTupleType([Element(element), h.Int]);
    }

    private IMistType Element(string name)
    {
        var none = h.Built.Type("Void");

        return name switch
        {
            "object" => root,
            "unknown" => UnknownType.Instance,
            "string" => h.String,
            "optional string" => new UnionType([h.String, none]),
            "int" => h.Int,
            "long" => h.Built.Type("Int64"),
            "optional int" => new UnionType([h.Int, none]),
            "int or string" => new UnionType([h.Int, h.String]),
            "animal" => animal,
            "dog" => dog,
            "nested object" => Pair("object"),
            "nested string" => Pair("string"),
            "list of int" => h.Built.Interner.GetOrCreateConstructedType(list, [h.Int]),
            "list of unknown" => h.Built.Interner.GetOrCreateConstructedType(list, [UnknownType.Instance]),
            "list of a spread" => h.Built.Interner.GetOrCreateConstructedType(list, [new TupleType([new SpreadType(open)])]),
            "sized 3" => h.Built.Interner.GetOrCreateConstructedType(sized, [new LiftedType(h.Int, 3L)]),
            "sized unknown" => h.Built.Interner.GetOrCreateConstructedType(sized, [UnknownType.Instance]),
            "function" => h.Built.Interner.GetOrCreateFunctionType([h.Int], h.Int),
            "pure function" => h.Built.Interner.GetOrCreateFunctionType([h.Int], h.Int, isPure: true),
            "open" => open,
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }
}