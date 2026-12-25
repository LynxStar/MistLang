using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedExchangeTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("outside", false)]
    [InlineData("outside", true)]
    [InlineData("this", false)]
    [InlineData("this", true)]
    [InlineData("bare", false)]
    [InlineData("bare", true)]
    [Trait("Tier", "1")]
    public void AComponentIsAnOperandHoweverItIsNamed(string naming, bool nested)
    {
        foreach(var packed in new[] { false, true })
        {
            var ancestor = HandBuiltModel.Struct("Base");
            var owner = InheritedPackedStorageTests.Derived(ancestor, packed);

            Assert.Null(ExchangeDecision.NotAnOperand(Named(ancestor, owner, naming, nested)));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AWholePackedStructIsAnOperand()
    {
        var owner = InheritedPackedStorageTests.Derived(HandBuiltModel.Struct("Base"), packed: true);

        Assert.Null(ExchangeDecision.NotAnOperand(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", owner))));
    }

    [Theory]
    [InlineData("swap-left")]
    [InlineData("swap-right")]
    [InlineData("replace")]
    [InlineData("take-from")]
    [InlineData("take-into")]
    [Trait("Tier", "2")]
    public void EveryOperatorAcceptsAComponentAtItsOperand(string form)
    {
        foreach(var packed in new[] { false, true })
        {
            var ancestor = HandBuiltModel.Struct("Base");
            var operand = Named(ancestor, InheritedPackedStorageTests.Derived(ancestor, packed), "outside", nested: false);

            Assert.Empty(built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Exchange(form, operand))));
        }
    }

    [Theory]
    [InlineData("swap-left", false)]
    [InlineData("swap-right", true)]
    [InlineData("replace", false)]
    [InlineData("replace", true)]
    [InlineData("take-from", false)]
    [InlineData("take-into", true)]
    [Trait("Tier", "2")]
    public void ABodyThatPackedStructsInheritAcceptsComponents(string form, bool nested)
    {
        foreach(var packed in new[] { false, true })
        {
            var ancestor = HandBuiltModel.Struct("Base");
            var body = HandBuiltModel.Block(Exchange(form, Named(ancestor, ancestor, "bare", nested)));
            ancestor.MethodsList.Add(new Method("Run", built.Type("Void"), [], default) { DeclaringType = ancestor, Body = body });
            var first = InheritedPackedStorageTests.Derived(ancestor, packed);
            var second = InheritedPackedStorageTests.Derived(ancestor, packed);

            Assert.Empty(built.Analyze(new ExchangeAnalyzer(), body, types: [ancestor, first, second], owner: ancestor));
            Assert.Empty(built.Analyze(new PackedStorageAnalyzer(), body, types: [ancestor, first, second], owner: ancestor));
        }
    }

    private static Expression Named(StructType ancestor, StructType receiver, string naming, bool nested)
    {
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var part = HandBuiltModel.Struct("Part");
        var field = (Field)InheritedPackedStorageTests.Stored(ancestor, nested ? part : number, property: false);
        var at = HandBuiltModel.Node(nested ? 0 : 25);
        Expression named = naming switch
        {
            "bare" => new FieldReferenceExpression(at, field) { ImplicitReceiver = receiver },
            "this" => Access(at, new ThisExpression(HandBuiltModel.Node(), receiver), field),
            _ => Access(at, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", receiver)), field),
        };
        return nested ? Access(HandBuiltModel.Node(25), named, (Field)InheritedPackedStorageTests.Stored(part, number, property: false)) : named;
    }

    private static MemberAccessExpression Access(Storm.Runtime.SyntaxNode node, Expression receiver, Field field)
    {
        return new MemberAccessExpression(node, receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private ExpressionStatement Exchange(string form, Expression operand)
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", operand.Type));
        return HandBuiltRefinements.Evaluate(form switch
        {
            "swap-left" => new SwapExpression(HandBuiltModel.Node(), operand, other, built.Type("Void")),
            "swap-right" => new SwapExpression(HandBuiltModel.Node(), other, operand, built.Type("Void")),
            "replace" => new ReplaceExpression(HandBuiltModel.Node(), operand, other, operand.Type),
            "take-from" => HandBuiltRefinements.Assign(other, Taken(operand)),
            _ => HandBuiltRefinements.Assign(operand, Taken(other)),
        });
    }

    private static ReplaceExpression Taken(Expression source)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), source, new DefaultExpression(HandBuiltModel.Node(), source.Type), source.Type, isTake: true);
    }
}