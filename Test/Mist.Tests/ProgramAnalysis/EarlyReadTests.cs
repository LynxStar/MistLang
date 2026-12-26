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

    [Theory]
    [InlineData("method", "MIST0222")]
    [InlineData("method-on-this", "MIST0222")]
    [InlineData("this", "MIST0222")]
    [InlineData("getter", "MIST0222")]
    [InlineData("setter", "MIST0222")]
    [InlineData("method-value", "MIST0222")]
    [InlineData("lambda", "MIST0222")]
    [InlineData("local-function", "MIST0221")]
    [InlineData("static-method", null)]
    [InlineData("automatic-property", null)]
    [InlineData("writing-local-function", null)]
    public void NestedWritesDoNotExcuseAnEarlierReadByOtherCode(string use, string? expected)
    {
        Assert.Equal(expected is null ? [] : [expected], Findings([.. Use(use), Write(Leaf())]));
        Assert.Empty(Findings([Write(Leaf()), .. Use(use)]));
        Assert.Empty(Findings([.. Use(use), Write(Item())]));
        Assert.Empty(Findings([.. Use(use), Write(Element(Item(), outer, 1))]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachPathJudgesItsOwnEarlyRead(bool completesWhole)
    {
        var condition = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("condition", model.Type("Boolean")));
        var early = HandBuiltModel.Block([.. Use("method"), Write(completesWhole ? Item() : Leaf())]);
        var branch = new IfStatement(condition, early, HandBuiltModel.Block(Write(Leaf())));

        Assert.Equal(completesWhole ? [] : ["MIST0222"], Findings([branch]));
    }

    [Fact]
    public void AStaticConstructorFollowsTheCallsItMakes()
    {
        var slots = new HandBuiltSlots();
        var integer = outer.ElementTypes[0];
        var bag = HandBuiltSlots.Generic(HandBuiltModel.Class("Bag"), "N", slots.Int);
        var positive = slots.Closed(bag, new RefinementArgument(slots.Int, slots.ZeroOrPositive, null));
        var nested = new TupleType([positive, integer]);
        var whole = new TupleType([integer, nested]);
        var held = new Field("Shared", whole, OwnershipKind.Unrestricted, Public with { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(held);
        Expression leaf()
        {
            return Element(Element(new FieldReferenceExpression(HandBuiltModel.Node(), held), whole, 1), nested, 0);
        }

        var reads = Method("Reads", isStatic: true, new ExpressionStatement(leaf()));
        var ignores = Method("Ignores", isStatic: true);

        Assert.Equal(["MIST0222"], Findings([Call(reads), Write(leaf())], isStatic: true));
        Assert.Empty(Findings([Call(ignores), Write(leaf())], isStatic: true));
        Assert.Empty(Findings([Write(leaf()), Call(reads)], isStatic: true));
    }

    private Statement[] Use(string use)
    {
        var node = HandBuiltModel.Node();
        var method = Method("Read", isStatic: use == "static-method");
        var self = new ThisExpression(node, owner);
        switch(use)
        {
            case "method" or "static-method":
                return [Call(method)];

            case "method-on-this":
                var access = new MemberAccessExpression(node, self, method.Name, need);
                return [new ExpressionStatement(new InvocationExpression(node, access, [], need, method, []))];

            case "this":
                return [new ExpressionStatement(self)];

            case "method-value":
                return [new ExpressionStatement(new FunctionReferenceExpression(node, null, method, new FunctionType([], need)))];

            case "lambda":
                return [new ExpressionStatement(new LambdaExpression(node, [], Leaf(), null, false, new FunctionType([], need)))];

            case "local-function" or "writing-local-function":
                var function = new Method("Local", need, [], default)
                {
                    Body = HandBuiltModel.Block(use == "local-function" ? new ExpressionStatement(Leaf()) : Write(Leaf())),
                };
                return [new LocalFunctionStatement(function, []), Call(function)];

            default:
                var accessor = use == "automatic-property" ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = HandBuiltModel.Block() };
                var property = new Property("Computed", model.Type("Int32"), Public) { DeclaringType = owner, Getter = accessor, Setter = accessor };
                var reference = new PropertyReferenceExpression(node, property);
                return [use == "setter" ? Write(reference) : new ExpressionStatement(reference)];
        }
    }

    private Method Method(string name, bool isStatic, params Statement[] body)
    {
        return new Method(name, need, [], Public with { IsStatic = isStatic }) { DeclaringType = owner, Body = HandBuiltModel.Block(body) };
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

    private MemberAccessExpression Leaf()
    {
        return Element(Element(Item(), outer, 1), inner, 0);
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

    private IEnumerable<string> Findings(Statement[] statements, bool isStatic = false)
    {
        var body = HandBuiltModel.Block(statements);
        var constructor = new Constructor(owner.Name, owner, [], Public with { IsStatic = isStatic })
        {
            Body = body,
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(37),
        };

        return model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor).Select(finding => finding.Number.Value);
    }
}