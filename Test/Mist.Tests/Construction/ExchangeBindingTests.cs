using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "3")]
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
        """;

    protected override string Preamble { get; } = "var holder = new Node(1, void); var a = 1; var b = 2;";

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
        var assignment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(BodyIn("Node? held = void; held := holder.Next;").Statements[^1]).Expression);

        var taken = Assert.IsType<ReplaceExpression>(assignment.Value);
        Assert.True(taken.IsTake);
        Assert.Equal("held", Assert.IsType<LocalReferenceExpression>(assignment.Target).Local.Name);
        Assert.Equal("Next", Assert.IsType<MemberAccessExpression>(taken.Slot).MemberName);
        Assert.Same(taken.Slot.Type, Assert.IsType<DefaultExpression>(taken.Value).Type);
    }

    [Fact]
    public void ATakeDeclarationIsALocalInitializedByTheTake()
    {
        var typed = DeclarationIn("owned Node? top := holder.Next;", "");
        var inferred = DeclarationIn("var top := holder.Next;", "");

        Assert.True(Assert.IsType<ReplaceExpression>(typed.Initializer).IsTake);
        Assert.Equal(OwnershipKind.Owned, typed.Local.Ownership);
        Assert.Same(Assert.IsType<ReplaceExpression>(inferred.Initializer).Type, inferred.Local.Type);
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