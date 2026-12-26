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
    [InlineData("field", "MIST0222")]
    [InlineData("element", "MIST0222")]
    [InlineData("element-of-method", "MIST0222")]
    [InlineData("element-of-method-on-this", "MIST0222")]
    [InlineData("element-of-getter", "MIST0222")]
    [InlineData("element-of-getter-on-this", "MIST0222")]
    [InlineData("element-of-local-function", "MIST0221")]
    [InlineData("compound", "MIST0222")]
    [InlineData("swap", "MIST0222")]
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
    [InlineData("leaf")]
    [InlineData("whole")]
    [InlineData("endless")]
    public void AnEarlyReadOnOnePathIsRefusedWhenAnotherCompletesTheStorageInside(string ending)
    {
        var condition = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("condition", model.Type("Boolean")));
        Statement end = ending switch
        {
            "leaf" => Write(Leaf()),
            "whole" => Write(Item()),
            _ => new WhileStatement(HandBuiltModel.Literal(model.Type("Boolean"), true), HandBuiltModel.Block()),
        };
        var branch = new IfStatement(condition, HandBuiltModel.Block([.. Use("method"), end]), HandBuiltModel.Block(Write(Leaf())));

        Assert.Equal(["MIST0222"], Findings([branch]));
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
        var read = new ExpressionStatement(Element(Element(Call(function).Expression, outer, 1), inner, 0));

        Assert.Equal(["MIST0221"], Findings([declaration, new LocalFunctionStatement(function, []), read, Write(Item())]));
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
            case "field":
                return [new ExpressionStatement(Item())];

            case "element":
                return [new ExpressionStatement(Leaf())];

            case "compound":
                return [new ExpressionStatement(new CompoundAssignmentExpression(node, Leaf(), BinaryOperatorKind.Add, HandBuiltModel.Literal(need), need, null, IncrementForm.None))];

            case "swap":
                var other = new LocalReferenceExpression(node, new LocalVariable("other", need));
                return [new ExpressionStatement(new SwapExpression(node, Leaf(), other, need))];

            case "element-of-method" or "element-of-method-on-this" or "element-of-getter" or "element-of-getter-on-this" or "element-of-local-function":
                return ElementOf(use);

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

    private Statement[] ElementOf(string source)
    {
        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, owner);
        var get = new Method("Get", outer, [], Public) { DeclaringType = owner, Body = HandBuiltModel.Block() };
        var local = new Method("Local", outer, [], default) { Body = HandBuiltModel.Block(new ExpressionStatement(Item())) };
        var computed = new Property("Computed", outer, Public) { DeclaringType = owner, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        var result = source switch
        {
            "element-of-method" => Call(get).Expression,
            "element-of-method-on-this" => new InvocationExpression(node, new MemberAccessExpression(node, self, get.Name, outer), [], outer, get, []),
            "element-of-getter" => new PropertyReferenceExpression(node, computed),
            "element-of-getter-on-this" => new MemberAccessExpression(node, self, computed.Name, outer, member: new PropertyResult(computed, owner, [])),
            _ => Call(local).Expression,
        };
        var read = new ExpressionStatement(Element(Element(result, outer, 1), inner, 0));
        return source == "element-of-local-function" ? [new LocalFunctionStatement(local, []), read] : [read];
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