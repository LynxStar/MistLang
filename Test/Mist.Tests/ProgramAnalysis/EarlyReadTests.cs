using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class EarlyReadTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();
    private readonly ClassType owner = HandBuiltModel.Class("Holder");
    private readonly ClassType need = HandBuiltModel.Class("Need");
    private readonly TupleType inner;
    private readonly TupleType outer;
    private readonly Field field;

    public EarlyReadTests()
    {
        var number = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = Public with { IsIntrinsic = true } };
        need.ConstructorsList.Add(new Constructor("Need", need, [new Parameter("value", number)], Public) { DeclaringType = need });
        inner = new TupleType([need, number]);
        outer = new TupleType([number, inner]);
        field = new Field("Item", outer, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
    }

    [Fact]
    public void AnInstanceCallBeforeANestedWriteDoesNotReadTheField()
    {
        var log = new Method("Log", model.Type("Void"), [], Public) { DeclaringType = owner, Body = HandBuiltModel.Block() };

        Assert.Empty(Findings([Call(log), Write(Leaf(Item()))]));
    }

    [Fact]
    public void ACompoundWriteThroughThisReportsTheUnassignedElementOnce()
    {
        var self = new ThisExpression(HandBuiltModel.Node(), owner);
        var item = new MemberAccessExpression(HandBuiltModel.Node(), self, field.Name, outer, member: new FieldResult(field, owner, []));
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), Leaf(item), BinaryOperatorKind.Add,
            HandBuiltModel.Literal(need), need, null, IncrementForm.None);

        Assert.Equal(["MIST0222"], Findings([new ExpressionStatement(compound)]));
    }

    [Fact]
    public void AnElementOfALocalFunctionResultReadsWhatTheFunctionCaptures()
    {
        var local = new LocalVariable("local", need);
        var function = new Method("Local", outer, [], default)
        {
            Body = HandBuiltModel.Block(new ExpressionStatement(new LocalReferenceExpression(HandBuiltModel.Node(), local))),
        };
        var declaration = new LocalDeclarationStatement(local, null);
        var read = new ExpressionStatement(Leaf(Call(function).Expression));

        Assert.Equal(["MIST0221"], Findings([declaration, new LocalFunctionStatement(function, []), read, Write(Item())]));
    }

    private static ExpressionStatement Call(Method method)
    {
        var node = HandBuiltModel.Node();
        return new ExpressionStatement(new InvocationExpression(node, new MethodReferenceExpression(node, method), [], method.ReturnType, method, []));
    }

    private FieldReferenceExpression Item()
    {
        return new(HandBuiltModel.Node(), field);
    }

    private MemberAccessExpression Leaf(Expression receiver)
    {
        return Element(Element(receiver, outer, 1), inner, 0);
    }

    private static MemberAccessExpression Element(Expression receiver, TupleType tuple, int index)
    {
        var item = tuple.PositionalFields[index];
        return new(HandBuiltModel.Node(), receiver, item.Name, item.Type, member: new FieldResult(item, tuple, []));
    }

    private static ExpressionStatement Write(Expression target)
    {
        return new(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(target.Type), target.Type));
    }

    private IEnumerable<string> Findings(Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var constructor = new Constructor(owner.Name, owner, [], Public)
        {
            Body = body,
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(37),
        };

        return model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor).Select(finding => finding.Number.Value);
    }
}