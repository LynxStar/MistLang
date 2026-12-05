using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ThisTierInferenceTests
{
    private readonly SignatureFragments s = new();

    private ClassType Cell => s.U.Gauge;

    private StructType Void => s.U.F.Void;

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("compound", true, ThisTier.Borrowed)]
    [InlineData("compound", false, ThisTier.None)]
    [InlineData("compound-through-this", true, ThisTier.Borrowed)]
    [InlineData("compound-through-this", false, ThisTier.None)]
    [InlineData("assign-through-this", true, ThisTier.Borrowed)]
    [InlineData("assign-through-this", false, ThisTier.None)]
    [InlineData("deconstruct", true, ThisTier.Borrowed)]
    [InlineData("deconstruct", false, ThisTier.None)]
    [InlineData("deconstruct-through-this", true, ThisTier.Borrowed)]
    [InlineData("deconstruct-through-this", false, ThisTier.None)]
    public void WritingAFieldNeedsBorrowedOnlyWhenTheReceiverTypeIsOwned(string shape, bool owned, ThisTier expected)
    {
        var owner = owned ? Cell : s.Typed(HandBuiltModel.Class("Ordinary"));
        var field = OwnedSlotFragments.Hold(owner, "N", s.U.F.Int32);
        var spelled = shape.EndsWith("through-this", StringComparison.Ordinal) ? Access(Self(owner), field) : (Expression)new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var one = HandBuiltModel.Literal(field.Type, 1L);
        var spare = new LocalVariable("spare", field.Type);
        var deconstructs = shape.StartsWith("deconstruct", StringComparison.Ordinal);
        Expression write = shape.StartsWith("compound", StringComparison.Ordinal)
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), spelled, BinaryOperatorKind.Add, one, field.Type, null, IncrementForm.None)
            : deconstructs
                ? new AssignmentExpression(HandBuiltModel.Node(), Tuple(spelled, UsesFragments.Ref(spare)), Tuple(one, HandBuiltModel.Literal(field.Type, 2L)), new TupleType([field.Type, field.Type]))
                : new AssignmentExpression(HandBuiltModel.Node(), spelled, one, field.Type);

        var body = deconstructs
            ? HandBuiltModel.Block(new LocalDeclarationStatement(spare, HandBuiltModel.Literal(field.Type, 0L)), SignatureFragments.Run(write))
            : HandBuiltModel.Block(SignatureFragments.Run(write));

        Assert.Equal(expected, Level(s.Method(owner, "Touch", Void, body)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(ThisTier.ReadonlyRef)]
    [InlineData(ThisTier.Frozen)]
    [InlineData(ThisTier.Borrowed)]
    [InlineData(ThisTier.Owned)]
    public void CallingAMethodOnThisNeedsTheCalleesDeclaredTier(ThisTier declared)
    {
        var callee = s.Method(Cell, "Close", Void, null);
        callee.DeclaredThisTier = declared;

        Assert.Equal(declared, Level(Body(Cell, "Finish", UsesFragments.Call(callee, Self(Cell)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CallingAMethodOnAnotherReceiverLeavesThisAtItsMinimumLevel()
    {
        var callee = s.Method(Cell, "Close", Void, null);
        callee.DeclaredThisTier = ThisTier.Owned;

        Assert.Equal(ThisTier.ReadonlyRef, Level(Body(Cell, "Finish", UsesFragments.Call(callee, Ref("other", Cell)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallOnThisThatAlsoLendsThisNeedsTheGreaterOfTheTwo()
    {
        var parameter = new Parameter("x", Cell, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var callee = s.Method(Cell, "Merge", Void, null, default, parameter);
        callee.DeclaredThisTier = ThisTier.ReadonlyRef;

        Assert.Equal(ThisTier.Borrowed, Level(Body(Cell, "Fold", UsesFragments.Call(callee, Self(Cell), Self(Cell)))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, ThisTier.Borrowed)]
    [InlineData(false, ThisTier.ReadonlyRef)]
    public void AMethodCallingItselfOnThisNeedsWhatItsOwnBodyDoes(bool writes, ThisTier expected)
    {
        var body = HandBuiltModel.Block();
        var method = s.Method(Cell, "Spin", Void, body);
        var recursive = SignatureFragments.Calls(method, Self(Cell));
        body.Statements = writes ? [recursive, s.Writes(s.U.V)] : [recursive];

        Assert.Equal(expected, Level(method));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompoundWriteToAFieldBothReadsAndWritesIt(bool throughThis)
    {
        var field = s.U.V;
        var target = throughThis ? Access(Self(Cell), field) : (Expression)new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var bump = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(field.Type, 1L), field.Type, null, IncrementForm.None);
        var view = new BodyView(_ => Holder.Owner, Holder.Borrowed, _ => null, Signatures.Empty, s.Clones());
        var read = UsesTable.Of(new FlowStep(FlowStepKind.Run, bump), view);
        var write = UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, bump), view);
        var place = BodyView.ThisPlace.Field(field);

        Assert.Contains(read.SelectMany(call => call.Uses), use => use.Place == place && use.Action == UseAction.Read);
        Assert.Contains(write.SelectMany(call => call.Uses), use => use.Place == place && use.Action == UseAction.Write);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStaticFieldWriteLeavesThisAtItsMinimumLevel()
    {
        var field = new Field("Count", s.U.F.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = Cell };
        Cell.FieldsList.Add(field);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var bump = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(field.Type, 1L), field.Type, null, IncrementForm.None);

        Assert.Equal(ThisTier.ReadonlyRef, Level(Body(Cell, "Count", bump)));
    }

    private ThisTier Level(Method method)
    {
        return s.Solve().Signatures.Of(method).Level;
    }

    private Method Body(ClassType owner, string name, Expression statement)
    {
        return s.Method(owner, name, Void, HandBuiltModel.Block(SignatureFragments.Run(statement)));
    }

    private static ThisExpression Self(ClassType owner)
    {
        return new ThisExpression(HandBuiltModel.Node(), owner);
    }

    private static LocalReferenceExpression Ref(string name, MistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static TupleLiteralExpression Tuple(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], new TupleType([.. elements.Select(element => element.Type)]));
    }
}