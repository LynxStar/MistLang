using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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

    [Theory]
    [InlineData("tuple", "(item, ((System.Func<int, int>)((int x) => x)))")]
    [InlineData("nested tuple", "(item, (count, ((System.Func<int, int>)((int x) => x))))")]
    [InlineData("array", "new[] { (item, ((System.Func<int, int>)((int x) => x))) }")]
    [InlineData("anonymous", "new { Value = ((System.Func<int, int>)((int x) => x)) }")]
    [InlineData("tuple in an anonymous", "new { Value = (count, ((System.Func<int, int>)((int x) => x))) }")]
    [InlineData("unnamed result", "(item, new[] { (int x) => item }[0])")]
    [InlineData("contextual", "(item, (int x) => x)")]
    [InlineData("nameable", "(count, (int x) => x)")]
    [InlineData("held", "(item, held)")]
    [InlineData("absent", "new[] { (item, ((int?)(null))) }")]
    public void APartWithoutATypeOfItsOwnIsCastOnlyWhereCSharpInfersTheWhole(string shape, string expected)
    {
        var integer = built.Type("Int32");
        var anonymous = new AnonymousType(["Value"], [integer]);
        var (item, count) = (Local("item", anonymous), Local("count", integer));
        var x = new LocalVariable("x", integer);
        var lambda = Lambda(x, new LocalReferenceExpression(HandBuiltModel.Node(), x));
        var (unnamed, optional) = (Lambda(x, item), new UnionType([integer, built.Type("Void")]));
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var inner = Tuple([integer, lambda.Type], count, lambda);
        var element = shape switch
        {
            "tuple" => Tuple([anonymous, lambda.Type], item, lambda),
            "nested tuple" => Tuple([anonymous, inner.Type], item, inner),
            "array" => Array(Tuple([anonymous, lambda.Type], item, lambda)),
            "anonymous" => Anonymous(lambda),
            "tuple in an anonymous" => Anonymous(inner),
            "unnamed result" => Tuple([anonymous, unnamed.Type], item, unnamed),
            "contextual" => new TupleLiteralExpression(HandBuiltModel.Node(), [item, lambda], [null, null], new TupleType([anonymous, lambda.Type])) { ContextualSlots = [anonymous, lambda.Type] },
            "nameable" => inner,
            "held" => Tuple([anonymous, lambda.Type], item, Local("held", lambda.Type)),
            _ => Array(Tuple([anonymous, optional], item, absent)),
        };

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(element, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }

    [Theory]
    [InlineData("unnamed", "choice switch { var _ => new[] { (int x) => item }[0], var _ => new[] { (int x) => item }[0] }")]
    [InlineData("nested", "choice switch { var _ => choice switch { var _ => new[] { (int x) => item }[0], var _ => new[] { (int x) => item }[0] }, var _ => new[] { (int x) => item }[0] }")]
    [InlineData("tuple part", "(item, choice switch { var _ => new[] { (int x) => item }[0], var _ => new[] { (int x) => item }[0] })")]
    [InlineData("held", "choice switch { var _ => (int x) => item, var _ => held }")]
    [InlineData("nameable", "choice switch { var _ => (int x) => x, var _ => (int x) => x }")]
    public void ASwitchArmIsGivenItsTypeOnlyWhereEveryArmIsALambdaOverAnAnonymousResult(string shape, string expected)
    {
        var integer = built.Type("Int32");
        var item = Local("item", new AnonymousType(["Value"], [integer]));
        var x = new LocalVariable("x", integer);
        var unnamed = Lambda(x, item);
        var named = Lambda(x, new LocalReferenceExpression(HandBuiltModel.Node(), x));
        var element = shape switch
        {
            "unnamed" => Switch(unnamed, unnamed),
            "nested" => Switch(Switch(unnamed, unnamed), unnamed),
            "tuple part" => Tuple([item.Type, unnamed.Type], item, Switch(unnamed, unnamed)),
            "held" => Switch(unnamed, Local("held", unnamed.Type)),
            _ => Switch(named, named),
        };

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(element, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, emitted);
    }

    [Theory]
    [InlineData("expression", "new[] { (item, new[] { (int x) => (item, ((long)(count))) }[0]) }")]
    [InlineData("block", "new[] { (item, new[] { (int x) => { return (item, ((long)(count))); } }[0]) }")]
    [InlineData("nested", "new[] { (item, new[] { (int x) => (int x) => (item, ((long)(count))) }[0]) }")]
    [InlineData("switch", "new[] { (item, choice switch { var _ => new[] { (int x) => (item, ((long)(count))) }[0], var _ => new[] { (int x) => (item, ((long)(count))) }[0] }) }")]
    [InlineData("contextual", "(item, (int x) => (item, count))")]
    public void ALambdaWritesItsResultAtItsSlotsWhereCSharpInfersItsType(string shape, string expected)
    {
        var (integer, wide) = (built.Type("Int32"), built.Type("Int64"));
        var (item, count) = (Local("item", new AnonymousType(["Value"], [integer])), Local("count", integer));
        var result = new TupleType([item.Type, wide]);
        var x = new LocalVariable("x", integer);
        var pair = new TupleLiteralExpression(HandBuiltModel.Node(), [item, count], [null, null], result) { ContextualSlots = [item.Type, wide] };
        var lambda = Lambda(x, pair);
        Expression part = shape switch
        {
            "block" => new LambdaExpression(HandBuiltModel.Node(), [x], null, HandBuiltModel.Block(new ReturnStatement(pair, result)), false, lambda.Type),
            "nested" => Lambda(x, lambda),
            "switch" => Switch(lambda, lambda),
            _ => lambda,
        };
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [item, part], [null, null], new TupleType([item.Type, part.Type])) { ContextualSlots = [item.Type, part.Type] };

        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(shape == "contextual" ? tuple : Array(tuple), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, Regex.Replace(emitted, @"\s+", " "));
    }

    private SwitchExpression Switch(params Expression[] results)
    {
        var arms = results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), built.Type("Int32"), null), null, result));
        return new SwitchExpression(HandBuiltModel.Node(), Local("choice", built.Type("Int32")), [.. arms], results[0].Type);
    }

    private static LambdaExpression Lambda(LocalVariable parameter, Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [parameter], result, null, false, new FunctionType([parameter.Type], result.Type));
    }

    private static AnonymousObjectExpression Anonymous(Expression value)
    {
        return new AnonymousObjectExpression(HandBuiltModel.Node(), [value], new AnonymousType(["Value"], [value.Type]));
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