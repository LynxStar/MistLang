using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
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

    private ArrayLiteralExpression Array(Expression element)
    {
        var type = new ConstructedType(built.Type("Array<,>"), [element.Type, new UnknownValueType(built.Type("Int32"))]);
        return new ArrayLiteralExpression(HandBuiltModel.Node(), element.Type, [element], type);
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