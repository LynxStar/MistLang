using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    [InlineData(0, null, false)]
    [InlineData(1, null, true)]
    [InlineData(1, 2, false)]
    public void AnElementPastAPackOfUnknownLengthIsNoOperand(int position, int? length, bool refused)
    {
        var (open, element) = OpenPack();
        var spread = new SpreadType(new TypeParameter("Us", 0, open.Scope, open) { PackKind = TypePackKind.Unbracketed, PackLength = length });
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a",
            new ConstructedType(open, [new LiftedType(number, new TypePackValue([spread, number]))])));
        var projected = new Field($"Item{position + 1}", number, default, default) { StorageSource = element.StorageSource, StorageElementIndex = position };

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(Access(receiver, projected)) is not null);
    }

    [Fact]
    public void AnEmptyForwardedPackLeavesTheFollowingElementAvailable()
    {
        var (open, element) = OpenPack();
        var parameter = open.TypeParametersList[0];
        var projection = new PackElementType(parameter, 0) { Projection = new TupleType([new SpreadType(parameter), number]) };
        var field = new Field("Item1", projection, default, default) { StorageSource = element.StorageSource, StorageElementIndex = 0 };
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [0])!.Enter())
        {
            _ = BodyEmitter.Render(Access(Local("a"), field), diagnostics);
            Assert.Equal(TypeNameEmitter.Emit(number), TypeNameEmitter.Emit(projection));
        }

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void OnlyAnEmptyPackMakesDifferentFollowingTypesDisagree(int width, bool refused)
    {
        var (open, _) = OpenPack();
        var parameter = open.TypeParametersList[0];
        var left = ProjectedLocal("left", parameter, number);
        var right = ProjectedLocal("right", parameter, bag);
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [width])!.Enter())
        {
            _ = BodyEmitter.Render(Exchange("swap", left, right), diagnostics);
            _ = BodyEmitter.Render(new AssignmentExpression(HandBuiltModel.Node(), left, right, left.Type), diagnostics);
        }

        var reported = diagnostics.ToImmutableArray();
        Assert.Equal(refused, reported.Any(item => item.Number == ProgramAnalysisDiagnostics.SwapTypesDiffer.Number));
        Assert.Equal(refused, reported.Any(item => item.Number == ProgramAnalysisDiagnostics.NoImplicitConversion.Number));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void AFollowingTypeMustMeetTheConstraintUsedByACall(int width, bool refused)
    {
        var (open, _) = OpenPack();
        var parameter = open.TypeParametersList[0];
        var shape = new AbstractType("IShape", "g", null, null, null);
        parameter.ConstraintsList.Add(new TypeConstraint(shape));
        var value = ProjectedLocal("value", parameter, number);
        var method = new Method("Area", number, [], default) { DeclaringType = shape };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), value, method.Name, number);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], number, method, []);
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [width])!.Enter())
        {
            _ = BodyEmitter.Render(value, diagnostics);
            Assert.Empty(diagnostics.ToImmutableArray());
            _ = BodyEmitter.Render(call, diagnostics);
        }

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(item => item.Number == ProgramAnalysisDiagnostics.ConstraintNotSatisfied.Number));
    }

    [Fact]
    public void AShortPackHasNoElementToCompareWithTheFollowingType()
    {
        var (open, element) = OpenPack();
        var target = ProjectedLocal("target", open.TypeParametersList[0], number);
        var missing = Access(Local("a"), element);
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [0])!.Enter())
        {
            _ = BodyEmitter.Render(new AssignmentExpression(HandBuiltModel.Node(), target, missing, target.Type), diagnostics);
        }

        Assert.Equal(ProgramModelDiagnostics.UnprovenPackIndex.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    private static LocalReferenceExpression ProjectedLocal(string name, TypeParameter pack, StructType following)
    {
        var projection = new PackElementType(pack, 0) { Projection = new TupleType([new SpreadType(pack), following]) };
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, projection));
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