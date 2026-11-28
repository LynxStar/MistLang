using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The AST to program model seam for the exchange operators: what the parser yields for each form binds to the swap, take
/// or replace the model carries, with its operands as locations.
/// </summary>
[Trait("Tier", "4")]
public sealed class ExchangeBindingTests : ProgramModelProbe
{
    public ExchangeBindingTests()
        : base("MistExchangeBinding_")
    {
    }

    protected override string Fixtures { get; } = """
        public class Node
        {
            public int Value;
            public Node? Next;

            public Node(int value, Node? next)
            {
                this.Value = value;
                this.Next = next;
            }
        }

        public owned class Cell
        {
            public Cell? Next;

            public Cell()
            {
                this.Next = void;
            }
        }
        """;

    protected override string Preamble { get; } = "var holder = new Node(1, void); var a = 1; var b = 2; var cell = new Cell();";

    [Fact]
    public void ASwapBindsBothOperandsAsLocations()
    {
        var swap = Assert.IsType<SwapExpression>(Assert.IsType<ExpressionStatement>(BodyIn("a :=: b;").Statements[^1]).Expression);

        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(swap.Left).Local.Name);
        Assert.Equal("b", Assert.IsType<LocalReferenceExpression>(swap.Right).Local.Name);
    }

    [Fact]
    public void ATakeIntoAnExistingLocationAssignsTheReplaceOfItsSourceWithItsDefault()
    {
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(BodyIn("int held = 0; held := a;").Statements[^1]).Expression);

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
        var last = BodyIn(statements).Statements[^1];
        var value = last is LocalDeclarationStatement declaration ? declaration.Initializer : Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(last).Expression).Value;

        var taken = Assert.IsType<ReplaceExpression>(value);
        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(taken.Value).Reading);
        Assert.Same(taken.Slot.Type, taken.Value.Type);
    }

    [Fact]
    public void ATakeDeclarationIsALocalInitializedByTheTake()
    {
        var typed = DeclarationIn("owned Cell? top := cell.Next;", "");
        var inferred = DeclarationIn("var top := holder.Next;", "");

        Assert.True(Assert.IsType<ReplaceExpression>(typed.Initializer).IsTake);
        Assert.Equal(OwnershipKind.Owned, typed.Local.Ownership);
        Assert.Same(Assert.IsType<ReplaceExpression>(inferred.Initializer).Type, inferred.Local.Type);
    }

    [Theory]
    [InlineData("for (var n := holder.Next; n is Node; n = void) { }")]
    [InlineData("for (Node? n := holder.Next; n is Node; n = void) { }")]
    public void AForInitializerDeclaresItsLocalByATake(string loop)
    {
        var initializer = Assert.IsType<LocalDeclarationStatement>(Assert.IsType<ForStatement>(BodyIn(loop).Statements[^1]).Initializer);

        Assert.Equal("n", initializer.Local.Name);
        Assert.True(Assert.IsType<ReplaceExpression>(initializer.Initializer).IsTake);
    }

    [Theory]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); cur := cur.Next;")]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); Node? old = cur =: cur.Next;")]
    [InlineData("Node? cur = holder; cur ??= new Node(0, void); cur :=: cur.Next;")]
    public void AnOperandReadThroughANarrowedLocalIsBoundBeforeTheExchangeWidensIt(string statements)
    {
        Assert.Empty(BuildRun(statements).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void AnExchangeWidensItsLocalOperandForWhatFollows()
    {
        var errors = BuildRun("Node? cur = holder; cur ??= new Node(0, void); cur := cur.Next; var after = cur.Next;").Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.Equal("MIST0301", Assert.Single(errors).Number.Value);
    }

    [Fact]
    public void AReplaceIsAValueWhereverAnExpressionStands()
    {
        var created = InitializerOf<NewExpression>("var made = new Node(3, holder.Next =: void);");

        var replace = Assert.IsType<ReplaceExpression>(created.Arguments[1]);
        Assert.False(replace.IsTake);
        Assert.Same(replace.Slot.Type, replace.Type);
    }

    [Fact]
    public void AReplaceAssociatesToTheRightOfAnAssignment()
    {
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(BodyIn("var old = 0; old = a =: b;").Statements[^1]).Expression);

        Assert.Equal("old", Assert.IsType<LocalReferenceExpression>(assignment.Target).Local.Name);
        Assert.Equal("a", Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReplaceExpression>(assignment.Value).Slot).Local.Name);
    }

    [Fact]
    public void AnOperandTakesItsDeclaredTypeNotANarrowedOne()
    {
        var body = BodyIn("int? maybe = void; maybe ??= 4; maybe =: void;");

        var replace = Assert.IsType<ReplaceExpression>(Assert.IsType<ExpressionStatement>(body.Statements[^1]).Expression);
        Assert.False(Assert.IsType<LocalReferenceExpression>(replace.Slot).IsNarrowed);
    }
}