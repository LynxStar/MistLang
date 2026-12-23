using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// C# has no name for an anonymous type, so an array whose element holds one anywhere is spelled without an element type.
[Trait("Tier", "1")]
public sealed class AnonymousArrayEmissionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("anonymous", "new[] { item }")]
    [InlineData("array", "new[] { new[] { item } }")]
    [InlineData("tuple", "new[] { (item, count) }")]
    [InlineData("tuple with a widened part", "new[] { (item, ((long)(count))) }")]
    [InlineData("nested tuple with a widened part", "new[] { ((item, ((long)(count))), count) }")]
    [InlineData("named tuple", "new (int, long)[] { (count, count) }")]
    public void AnArrayIsSpelledWithoutAnElementTypeOnlyWhereTheElementHoldsAnAnonymousType(string shape, string expected)
    {
        var (integer, wide) = (built.Type("Int32"), built.Type("Int64"));
        var anonymous = new AnonymousType(["Value"], [integer]);
        var (item, count) = (Local("item", anonymous), Local("count", integer));
        var pair = Tuple([anonymous, wide], item, count);
        var element = shape switch
        {
            "anonymous" => item,
            "array" => Array(item),
            "tuple" => Tuple([anonymous, integer], item, count),
            "tuple with a widened part" => pair,
            "nested tuple with a widened part" => Tuple([pair.Type, integer], pair, count),
            _ => Tuple([integer, wide], count, count),
        };

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(Array(element), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }

    [Theory]
    [InlineData("widened", "new[] { (held is var __ ? (__.Item1, (long)(__.Item2)) : default) }")]
    [InlineData("nested", "new[] { (held is var __ ? ((__.Item1.Item1, (long)(__.Item1.Item2)), __.Item2) : default) }")]
    [InlineData("part of a literal", "new[] { ((held is var __ ? (__.Item1, (long)(__.Item2)) : default), count) }")]
    [InlineData("same", "new[] { held }")]
    [InlineData("named", "new[] { held }")]
    [InlineData("nameable", "new (int, long)[] { held }")]
    public void AHeldTupleIsRebuiltAtItsSlotsOnlyWhereAnUnnamedElementTypeWouldDiffer(string shape, string expected)
    {
        var (integer, wide) = (built.Type("Int32"), built.Type("Int64"));
        var anonymous = new AnonymousType(["Value"], [integer]);
        var (narrow, widened) = (new TupleType([anonymous, integer]), new TupleType([anonymous, wide]));
        var (element, slot) = shape switch
        {
            "widened" => (Local("held", narrow), widened),
            "nested" => (Local("held", new TupleType([narrow, integer])), new TupleType([widened, integer])),
            "part of a literal" => (Tuple([widened, integer], Local("held", narrow), Local("count", integer)), new TupleType([widened, integer])),
            "same" => (Local("held", narrow), narrow),
            "named" => (Local("held", new NamedTupleType(narrow, ["item", "count"])), narrow),
            _ => (Local("held", new TupleType([integer, integer])), (IMistType)new TupleType([integer, wide])),
        };

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(Array(element, slot), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, Regex.Replace(emitted, "__[a-z]+[0-9]+", "__"));
    }

    private ArrayLiteralExpression Array(Expression element, IMistType? slot = null)
    {
        slot ??= element.Type;
        var type = new ConstructedType(built.Type("Array<,>"), [slot, new UnknownValueType(built.Type("Int32"))]);
        return new ArrayLiteralExpression(HandBuiltModel.Node(), slot, [element], type);
    }

    private static Expression Tuple(IReadOnlyList<IMistType> slots, params Expression[] parts)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), parts, [null, null], new TupleType([.. slots]));
    }

    private static Expression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}