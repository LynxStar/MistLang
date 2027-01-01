using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExchangeFragmentBindingTests
{
    private readonly BindingFragments fragments = new();

    public ExchangeFragmentBindingTests()
    {
        var integer = fragments.Built.Type("Int32");
        var node = HandBuiltModel.Class("Node");
        var cell = HandBuiltModel.Class("Cell");
        cell.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        foreach(var type in new[] { node, cell })
        {
            fragments.Register(type);
            var next = fragments.Built.Interner.GetOrCreateUnionType([type, fragments.Built.Type("Void")]);
            type.FieldsList.Add(new Field("Next", next, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = type });
        }

        _ = CallFragments.Constructor(node, integer, node.FieldsList[0].Type);
        _ = fragments.Local("holder", node);
        _ = fragments.Local("cell", cell);
        _ = fragments.Local("a", integer);
        _ = fragments.Local("b", integer);
    }

    [Fact]
    public void ASwapBindsBothOperandsAsLocations()
    {
        var swap = Assert.IsType<SwapExpression>(Assert.IsType<ExpressionStatement>(fragments.BindStatements("a :=: b;").Statements[^1]).Expression);

        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(swap.Left).Local.Name);
        Assert.Equal("b", Assert.IsType<LocalReferenceExpression>(swap.Right).Local.Name);
    }

    [Fact]
    public void ATakeIntoAnExistingLocationAssignsTheReplaceOfItsSourceWithItsDefault()
    {
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(fragments.BindStatements("int held = 0; held := a;").Statements[^1]).Expression);

        var taken = Assert.IsType<ReplaceExpression>(assignment.Value);
        Assert.True(taken.IsTake);
        Assert.Equal("held", Assert.IsType<LocalReferenceExpression>(assignment.Target).Local.Name);
        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(taken.Slot).Local.Name);
        Assert.Same(taken.Slot.Type, Assert.IsType<DefaultExpression>(taken.Value).Type);
    }

    [Theory]
    [InlineData("Node? held = void; held := holder.Next;")]
    [InlineData("Node | string | void wide = \"w\"; var held := wide;")]
    public void ATakeFromASourceThatCanHoldVoidLeavesVoidBehind(string statements)
    {
        var last = fragments.BindStatements(statements).Statements[^1];
        var value = last is LocalDeclarationStatement declaration ? declaration.Initializer : Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(last).Expression).Value;

        var taken = Assert.IsType<ReplaceExpression>(value);
        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(taken.Value).Reading);
        Assert.Same(taken.Slot.Type, taken.Value.Type);
    }

    [Fact]
    public void ATakeDeclarationIsALocalInitializedByTheTake()
    {
        var typed = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("owned Cell? top := cell.Next;"));
        var inferred = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("var top := holder.Next;"));

        Assert.True(Assert.IsType<ReplaceExpression>(typed.Initializer).IsTake);
        Assert.Equal(OwnershipKind.Owned, typed.Local.Ownership);
        Assert.Same(Assert.IsType<ReplaceExpression>(inferred.Initializer).Type, inferred.Local.Type);
    }

    [Theory]
    [InlineData("for (var n := holder.Next; n is Node; n = void) { }")]
    [InlineData("for (Node? n := holder.Next; n is Node; n = void) { }")]
    public void AForInitializerDeclaresItsLocalByATake(string loop)
    {
        var initializer = Assert.IsType<LocalDeclarationStatement>(Assert.IsType<ForStatement>(fragments.BindStatements(loop).Statements[^1]).Initializer);

        Assert.Equal("n", initializer.Local.Name);
        Assert.True(Assert.IsType<ReplaceExpression>(initializer.Initializer).IsTake);
    }

    [Theory]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); cur := cur.Next;")]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); Node? old = cur =: cur.Next;")]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); cur :=: cur.Next;")]
    public void AnOperandReadThroughANarrowedLocalIsBoundBeforeTheExchangeWidensIt(string statements)
    {
        _ = fragments.BindStatements(statements);

        Assert.Empty(fragments.Errors());
    }

    [Fact]
    public void AnExchangeWidensItsLocalOperandForWhatFollows()
    {
        _ = fragments.BindStatements("Node? cur = holder; cur ??= new Node(0, void); cur := cur.Next; var after = cur.Next;");

        Assert.Equal("MIST0301", Assert.Single(fragments.Errors()).Number.Value);
    }

    [Fact]
    public void AReplaceIsAValueWhereverAnExpressionStands()
    {
        var created = Assert.IsType<NewExpression>(
            Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("var made = new Node(3, holder.Next =: void);")).Initializer);

        var replace = Assert.IsType<ReplaceExpression>(created.Arguments[1]);
        Assert.False(replace.IsTake);
        Assert.Same(replace.Slot.Type, replace.Type);
    }

    [Fact]
    public void AReplaceAssociatesToTheRightOfAnAssignment()
    {
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(fragments.BindStatements("var old = 0; old = a =: b;").Statements[^1]).Expression);

        Assert.Equal("old", Assert.IsType<LocalReferenceExpression>(assignment.Target).Local.Name);
        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReplaceExpression>(assignment.Value).Slot).Local.Name);
    }

    [Fact]
    public void AnOperandTakesItsDeclaredTypeNotANarrowedOne()
    {
        var body = fragments.BindStatements("int? maybe = void; maybe ??= 4; maybe =: void;");

        var replace = Assert.IsType<ReplaceExpression>(Assert.IsType<ExpressionStatement>(body.Statements[^1]).Expression);
        Assert.False(Assert.IsType<LocalReferenceExpression>(replace.Slot).IsNarrowed);
    }
}