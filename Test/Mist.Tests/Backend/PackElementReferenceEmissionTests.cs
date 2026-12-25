using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// Tier 2: C# gives no reference to a property, and an element of a pack is one under its own name.
[Trait("Tier", "2")]
public sealed class PackElementReferenceEmissionTests
{
    private readonly StructType number = HandBuiltModel.Struct("Number");
    private readonly StructType bag = HandBuiltModel.Struct("Bag");
    private readonly Dictionary<string, LocalReferenceExpression> locals = new(StringComparer.Ordinal);
    private readonly Field pack;

    public PackElementReferenceEmissionTests()
    {
        pack = new Field("Item", new TupleType([number, number]), default, default) { DeclaringType = bag };
        bag.FieldsList.Add(pack);
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void AnExchangeRefersToTheTupleThatStoresTheElement(string operation)
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));

        Assert.Contains("ref a.Item.Item2", Emit(Exchange(operation, Through("a", 1), other)), StringComparison.Ordinal);
        Assert.Contains("ref this.Item.Item1", Emit(Exchange(operation, Named(0), other)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementIsOneLocationHoweverItIsNamed()
    {
        var whole = Access(Local("a"), pack);
        var positional = Access(whole, ((TupleType)pack.Type).PositionalFields[0]);

        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), positional));
        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), Through("a", 0)));
        Assert.True(ExchangeDecision.SameLocation(Named(1), Named(1)));
        Assert.False(ExchangeDecision.SameLocation(Through("a", 1), positional));
        Assert.False(ExchangeDecision.SameLocation(Through("b", 0), Through("a", 0)));
        Assert.False(ExchangeDecision.SameLocation(Named(0), Named(1)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void AnElementIsRefusedInAClosingTooShortToHoldIt(int width, bool refused)
    {
        var (open, element) = OpenPack();
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", open));
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", element.Type));
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [width])!.Enter())
        {
            _ = BodyEmitter.Render(Exchange("swap", Access(receiver, element), other), diagnostics);
            _ = BodyEmitter.Render(Access(receiver, element), diagnostics);
        }

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.UnprovenPackIndex.Number));
    }

    [Theory]
    [InlineData(0, null, true)]
    [InlineData(1, null, true)]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, false)]
    public void AnElementAtOrPastAPackOfUnknownLengthIsNoOperandWhereMoreFollows(int position, int? length, bool refused)
    {
        var (open, element) = OpenPack();
        var spread = new SpreadType(new TypeParameter("Us", 0, open.Scope, open) { PackKind = TypePackKind.Unbracketed, PackLength = length });
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a",
            new ConstructedType(open, [new LiftedType(number, new TypePackValue([spread, number]))])));
        var projected = new Field($"Item{position + 1}", number, default, default) { StorageSource = element.StorageSource, StorageElementIndex = position };

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(Access(receiver, projected)) is not null);
    }

    [Theory]
    [InlineData("swap", false, 0, 0, true)]
    [InlineData("assign", false, 0, 0, true)]
    [InlineData("swap", true, 0, 0, false)]
    [InlineData("assign", true, 1, 0, false)]
    [InlineData("swap", true, 1, 0, false)]
    [InlineData("swap", true, 1, 2, false)]
    public void OnlyTheSpreadItselfCanBeMissing(string operation, bool trailing, int index, int width, bool refused)
    {
        var (open, _) = OpenPack();
        var spread = new SpreadType(open.TypeParametersList[0]);
        var tuple = new TupleType(trailing ? [spread, number] : [spread]);
        var whole = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple));
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For(open.TypeParametersList, [width])!.Enter();
        var position = Access(whole, tuple.PositionalFields[index]);
        var emitted = BodyEmitter.Render(
            operation == "swap" ? Exchange("swap", position, other) : new AssignmentExpression(HandBuiltModel.Node(), position, other, number), diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.UnprovenPackIndex.Number));
        if(index == 1)
        {
            Assert.Contains($"whole.Item{width + 1}", emitted, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void AReplacementNeedsTheDeclaredElementAtTheProjectedPosition(int width, bool refused)
    {
        var (packParameter, access) = TrailingProjection();
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For([packParameter], [width])!.Enter();
        _ = BodyEmitter.Render(Exchange("replace", target, access), diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramAnalysisDiagnostics.ExchangeOperandNotALocation.Number));
    }

    [Theory]
    [InlineData("interpolation", 0, true)]
    [InlineData("interpolation", 2, false)]
    [InlineData("test", 3, false)]
    [InlineData("tuple", 2, false)]
    [InlineData("constructor", 2, false)]
    [InlineData("call", 2, false)]
    [InlineData("typed call", 2, true)]
    [InlineData("typed call", 1, false)]
    public void AProjectionInsideALambdaDependsOnItsImmediateUse(string form, int width, bool refused)
    {
        var (packParameter, access) = TrailingProjection();
        var node = HandBuiltModel.Node();
        var text = HandBuiltModel.Class("Text");
        IMistType parameter = form == "typed call" ? number : UnknownType.Instance;
        var callee = new LocalReferenceExpression(node, new LocalVariable("show", new FunctionType([parameter], text)));
        Expression result = form switch
        {
            "interpolation" => new InterpolatedStringExpression(node, [new InterpolatedStringHole(access)], text),
            "test" => new IsPatternExpression(node, access, new TypeTestPattern(node, number, null), HandBuiltModel.Struct("Boolean")),
            "tuple" => new TupleLiteralExpression(node, [Local("a"), access], [null, null], new TupleType([bag, number]))
            {
                ContextualSlots = [bag, UnknownType.Instance],
            },
            "constructor" => new NewExpression(node, text, [access], null, [], [parameter]),
            _ => new InvocationExpression(node, callee, [access], text, null, [parameter]),
        };
        var function = new FunctionType([], result.Type);
        var lambda = new LambdaExpression(node, [], result, null, false, function);
        var target = new LocalReferenceExpression(node, new LocalVariable("other", function));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For([packParameter], [width])!.Enter();
        MissingPackElements.Refuse(Exchange("replace", target, lambda), diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramAnalysisDiagnostics.ExchangeOperandNotALocation.Number));
    }

    [Fact]
    public void AReplacementTestsTheRuntimeTypeEvenWhenTheProjectionClosesToTheTestedType()
    {
        var (packParameter, access) = TrailingProjection();
        var node = HandBuiltModel.Node();
        var truth = HandBuiltModel.Struct("Boolean");
        var test = new NegatedPattern(node, number, new TypeTestPattern(node, number, null));
        var value = new IsPatternExpression(node, access, test, truth);
        var target = new LocalReferenceExpression(node, new LocalVariable("other", truth));

        using var closing = Monomorph.For([packParameter], [1])!.Enter();
        var emitted = Emit(Exchange("replace", target, value));

        Assert.Contains("((object)a.Item.Item2) is not", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("((object)", Emit(value), StringComparison.Ordinal);
    }

    private (TypeParameter Pack, MemberAccessExpression Access) TrailingProjection()
    {
        var (open, element) = OpenPack();
        var packParameter = new TypeParameter("Us", 0, bag.Scope, bag) { PackKind = TypePackKind.Unbracketed };
        var arguments = new TypePackValue([new SpreadType(packParameter), number]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", new ConstructedType(open, [new LiftedType(number, arguments)])));
        var projected = new Field("Item2", number, default, default) { StorageSource = element.StorageSource, StorageElementIndex = 1 };
        return (packParameter, Access(receiver, projected));
    }

    [Theory]
    [InlineData("swap", false)]
    [InlineData("replace", true)]
    [InlineData("take", true)]
    public void OnlyASwapReachesAnElementWhoseTypeIsASpread(string operation, bool refused)
    {
        var (open, _) = OpenPack();
        var tuple = new TupleType([new SpreadType(open.TypeParametersList[0]), number]);
        var first = Access(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple)), tuple.PositionalFields[0]);
        var exchange = Exchange(operation, first, first);

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(first, ExchangeDecision.IsByReference(exchange)) is not null);
    }

    private static (StructType Open, Field Element) OpenPack()
    {
        var open = HandBuiltModel.Struct("Open");
        var parameter = new TypeParameter("Ts", 0, open.Scope, open) { PackKind = TypePackKind.Unbracketed };
        open.TypeParametersList.Add(parameter);
        var aggregate = new Field("Item", new TupleType([new SpreadType(parameter)]), default, default) { DeclaringType = open };
        open.FieldsList.Add(aggregate);
        return (open, new Field("Item1", parameter.ElementAt(0), default, default) { StorageSource = aggregate, StorageElementIndex = 0 });
    }

    private static Expression Exchange(string operation, Expression target, Expression other)
    {
        return operation == "swap" ? new SwapExpression(HandBuiltModel.Node(), target, other, target.Type)
            : new ReplaceExpression(HandBuiltModel.Node(), target, other, target.Type, isTake: operation == "take");
    }

    private LocalReferenceExpression Local(string name)
    {
        var local = new LocalVariable(name, bag);
        return locals.TryGetValue(name, out var known) ? known : locals[name] = new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private MemberAccessExpression Through(string local, int index)
    {
        return Access(Local(local), Element(index));
    }

    private FieldReferenceExpression Named(int index)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), Element(index));
    }

    private Field Element(int index)
    {
        return new Field($"Item{index + 1}", number, default, default) { StorageSource = pack, StorageElementIndex = index };
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}