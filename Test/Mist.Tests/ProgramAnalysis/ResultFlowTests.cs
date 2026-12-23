using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ResultFlowTests
{
    private readonly ResultModel shapes = new();

    [Fact]
    public void PropagationEvaluatesOnceAndTheFailurePathLeavesAllScopesBeforeReturning()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var operand = new InvocationExpression(Node(), Literal(shapes.Integer), [], result, null, null);
        var propagation = shapes.Propagate(operand, result);
        var later = Literal(shapes.Integer, 5L);
        var inner = Block(new ExpressionStatement(propagation), new ExpressionStatement(later));
        var outer = Block(inner);
        var graph = FlowGraphBuilder.Build(outer);
        var steps = graph.Blocks.SelectMany(block => block.Steps).ToList();
        _ = Assert.Single(steps, step => ReferenceEquals(step.Node, operand));
        var failure = graph.Blocks.Single(block => block.Steps.Any(step => ReferenceEquals(step.Node, propagation.FailureReturn)));
        Assert.Equal([inner, outer], failure.Steps.Where(step => step.Kind == FlowStepKind.Leave).Select(step => step.Node));
        Assert.DoesNotContain(Reachable(failure).SelectMany(block => block.Steps), step => ReferenceEquals(step.Node, later));
    }

    [Fact]
    public void ConstructionTransfersTheOwnedPayloadAndRetainsOneCleanupOwner()
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        resource.MethodsList.Add(new Method("Drop", shapes.Void, [], default) { DeclaringType = resource });
        var payload = new LocalVariable("payload", resource);
        var result = new LocalVariable("result", shapes.Result(resource, shapes.Text));
        var declaration = new LocalDeclarationStatement(payload, Literal(resource));
        var wrapped = new ResultConstructionExpression(Node(), new LocalReferenceExpression(Node(), payload), (ConstructedType)result.Type, ProgramModel.Construction.Binding.ResultCase.Success);
        var destination = new LocalDeclarationStatement(result, wrapped);
        var plan = LocalLifetimes.Plan(Block(declaration, destination));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(payload));
        Assert.Contains(plan.MarksAfter(wrapped), mark => ReferenceEquals(mark.Owner, payload) && !mark.Owned);
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalResultThatIsNotHandedOnEndsItsLinearPayloadAtScopeExit(bool returned)
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var drop = new Method("Drop", shapes.Void, [], default) { DeclaringType = resource };
        resource.MethodsList.Add(drop);
        var type = shapes.Result(resource, shapes.Text);
        var result = new LocalVariable("result", type) { Ownership = OwnershipKind.Owned };
        var made = Literal(type);
        var last = returned ? new ReturnStatement(new LocalReferenceExpression(Node(), result), type) : new ReturnStatement(null, null);

        var exits = PurityJudge.ExitDrops(Block(new LocalDeclarationStatement(result, made), last), member: null);

        Assert.Equal(returned ? [] : [("result", drop, made.Node)], exits.Select(exit => (exit.Name, exit.Drop, exit.At)));
    }

    [Theory]
    [InlineData("lent to a frozen parameter", "propagated result")]
    [InlineData("discarded", "discarded result")]
    [InlineData("handed to an owned parameter", null)]
    [InlineData("returned", null)]
    public void APropagatedLinearPayloadEndsWithTheStatementUnlessItIsHandedOn(string use, string? expected)
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var drop = new Method("Drop", shapes.Void, [], default) { DeclaringType = resource };
        resource.MethodsList.Add(drop);
        var type = shapes.Result(resource, shapes.Text);
        var get = new Method("Get", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = resource };
        var payload = shapes.Propagate(new InvocationExpression(Node(), new MethodReferenceExpression(Node(), get), [], type, get, []), type);
        Statement used = use switch
        {
            "lent to a frozen parameter" => new ExpressionStatement(taking(OwnershipKind.Frozen)),
            "handed to an owned parameter" => new ExpressionStatement(taking(OwnershipKind.Owned)),
            "returned" => new ReturnStatement(new ResultConstructionExpression(Node(), payload, type, ProgramModel.Construction.Binding.ResultCase.Success), type),
            _ => new ExpressionStatement(payload),
        };

        var exits = PurityJudge.ExitDrops(Block(used), member: null);

        Assert.Equal(expected is null ? [] : [(expected, drop)], exits.Select(exit => (exit.Name, exit.Drop)));

        InvocationExpression taking(OwnershipKind ownership)
        {
            var parameter = new Parameter("given", resource, new ParameterModifier(IsReadonly: false, IsRef: false, ownership));
            var method = new Method("Use", shapes.Void, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = resource };
            return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [payload], shapes.Void, method, [resource]);
        }
    }

    [Theory]
    [InlineData("propagates", true)]
    [InlineData("calls", true)]
    [InlineData("propagates before a last one that adds", true)]
    [InlineData("adds", false)]
    [InlineData("reads a field", false)]
    [InlineData("reads a local", false)]
    [InlineData("names an enum member", false)]
    [InlineData("tests a constant", false)]
    [InlineData("tests a property", true)]
    [InlineData("switches over constants", false)]
    [InlineData("switches to an arm that propagates", true)]
    [InlineData("tests a call", true)]
    [InlineData("assigns a local", false)]
    [InlineData("casts to a wider type", false)]
    [InlineData("takes an enum's default", false)]
    public void APayloadHandedOnWithLaterOperandsEndsInTheScopeWhenOneOfThemCanLeave(string later, bool ends)
    {
        var (resource, drop, payload) = LinearPayload();
        var number = shapes.Result(shapes.Integer, shapes.Text);
        var local = new LocalReferenceExpression(Node(), new LocalVariable("k", shapes.Integer));
        var sum = new BinaryExpression(Node(), local, BinaryOperatorKind.Add, Literal(shapes.Integer, 1L), shapes.Integer)
        {
            Operator = new Operator(OperatorKind.Plus, shapes.Integer, [], new MemberModifiers { IsIntrinsic = true }),
        };
        var propagated = shapes.Propagate(Calls(Static(resource, "Num", number)), number);
        var called = Calls(Static(resource, "Same", shapes.Integer));
        var color = Enum("Color", shapes.Integer);
        var one = new ComparisonPattern(Node(), shapes.Integer, ComparisonKind.Equal, Literal(shapes.Integer, 1L));
        var size = new Property("Size", shapes.Integer, new MemberModifiers { IsPure = true }) { DeclaringType = resource, Getter = new PropertyAccessor() };
        Expression[] operands = later switch
        {
            "propagates" => [propagated],
            "calls" => [called],
            "propagates before a last one that adds" => [propagated, sum],
            "adds" => [sum],
            "names an enum member" => [new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), color), "Red", color, member: new EnumMemberResult(new EnumMember("Red", true, null), color))],
            "tests a constant" => [new IsPatternExpression(Node(), local, one, shapes.Boolean)],
            "tests a property" => [new IsPatternExpression(
                Node(), local, new PropertyPattern(Node(), shapes.Integer, [new PropertySubpattern(Node(), "Size", one, shapes.Integer, new PropertyResult(size, resource, []))]), shapes.Boolean)],
            "switches over constants" => [Switch(local, Literal(shapes.Integer, 5L))],
            "switches to an arm that propagates" => [Switch(local, propagated)],
            "tests a call" => [new IsPatternExpression(Node(), called, one, shapes.Boolean)],
            "assigns a local" => [new AssignmentExpression(Node(), local, Literal(shapes.Integer, 3L), shapes.Integer)],
            "casts to a wider type" => [new CastExpression(Node(), local, shapes.Integer, [], shapes.Integer)],
            "takes an enum's default" => [new DefaultExpression(Node(), color)],
            "reads a field" => [new FieldReferenceExpression(Node(), new Field("Limit", shapes.Integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = resource })],
            _ => [local],
        };
        var take = Static(resource, "Take", shapes.Void, [Owned(resource), .. operands.Select((_, i) => new Parameter($"n{i}", shapes.Integer))]);

        var exits = PurityJudge.ExitDrops(Block(new ExpressionStatement(Calls(take, [payload, .. operands]))), member: null);

        Assert.Equal(ends ? [("propagated result", drop)] : [], exits.Select(exit => (exit.Name, exit.Drop)));
    }

    [Theory]
    [InlineData("argument", "propagates", true)]
    [InlineData("argument", "switches to an arm that propagates", true)]
    [InlineData("argument", "calls", false)]
    [InlineData("argument", "is constant", false)]
    [InlineData("entry", "propagates", true)]
    [InlineData("entry", "calls", false)]
    [InlineData("entry", "is constant", false)]
    [InlineData("last entry", "propagates", false)]
    public void APayloadAnObjectTakesEndsInTheScopeWhenALaterInitializerEntryPropagates(string given, string entry, bool ends)
    {
        var (resource, drop, payload) = LinearPayload();
        var box = Class("Box");
        var constructor = new Constructor("Box", box, given == "argument" ? [Owned(resource)] : [], default) { DeclaringType = box };
        var held = new Field("Held", resource, default, default) { DeclaringType = box };
        var number = shapes.Result(shapes.Integer, shapes.Text);
        var propagated = shapes.Propagate(Calls(Static(resource, "Num", number)), number);
        var count = new ObjectInitializerAssignment(Node(), "N", entry switch
        {
            "propagates" => propagated,
            "switches to an arm that propagates" => Switch(new LocalReferenceExpression(Node(), new LocalVariable("k", shapes.Integer)), propagated),
            "calls" => Calls(Static(resource, "Same", shapes.Integer)),
            _ => Literal(shapes.Integer, 1L),
        }, shapes.Integer);
        var holding = new ObjectInitializerAssignment(Node(), "Held", payload, resource, member: new FieldResult(held, box, []));
        var creation = given switch
        {
            "argument" => new NewExpression(Node(), box, [payload], constructor, [count], [resource]),
            "entry" => new NewExpression(Node(), box, [], constructor, [holding, count], []),
            _ => new NewExpression(Node(), box, [], constructor, [count, holding], []),
        };

        var exits = PurityJudge.ExitDrops(Block(new ExpressionStatement(creation)), member: null);

        Assert.Equal(ends ? [("propagated result", drop)] : [], exits.Select(exit => (exit.Name, exit.Drop)));
    }

    [Fact]
    public void APayloadHandedToAMethodOfAnotherObjectIsHandedOn()
    {
        var (resource, _, payload) = LinearPayload();
        var sink = Class("Sink");
        var take = new Method("Take", shapes.Void, [Owned(resource)], default) { DeclaringType = sink };
        var receiver = new LocalReferenceExpression(Node(), new LocalVariable("s", sink));
        var call = new InvocationExpression(
            Node(), new MemberAccessExpression(Node(), receiver, "Take", shapes.Void, member: new MethodGroupResult([take])), [payload], shapes.Void, take, [resource]);

        Assert.Empty(PurityJudge.ExitDrops(Block(new ExpressionStatement(call)), member: null));
    }

    private (ClassType Resource, Method Drop, ResultPropagationExpression Payload) LinearPayload()
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var drop = new Method("Drop", shapes.Void, [], default) { DeclaringType = resource };
        resource.MethodsList.Add(drop);
        var type = shapes.Result(resource, shapes.Text);
        return (resource, drop, shapes.Propagate(Calls(Static(resource, "Get", type)), type));
    }

    private SwitchExpression Switch(Expression scrutinee, Expression first)
    {
        var one = new ComparisonPattern(Node(), shapes.Integer, ComparisonKind.Equal, Literal(shapes.Integer, 1L));
        return new SwitchExpression(Node(), scrutinee,
            [new SwitchArm(Node(), one, null, first), new SwitchArm(Node(), new CatchAllPattern(Node(), shapes.Integer, null), null, Literal(shapes.Integer, 2L))], shapes.Integer);
    }

    private static Parameter Owned(ClassType type)
    {
        return new Parameter("given", type, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned));
    }

    private static Method Static(ClassType holder, string name, IMistType returned, List<Parameter>? parameters = null)
    {
        return new Method(name, returned, parameters ?? [], new MemberModifiers { IsStatic = true }) { DeclaringType = holder };
    }

    private static InvocationExpression Calls(Method method, params IReadOnlyList<Expression> arguments)
    {
        return new InvocationExpression(
            Node(), new MethodReferenceExpression(Node(), method), arguments, method.ReturnType, method, [.. arguments.Select(argument => argument.Type)]);
    }

    [Fact]
    public void ACorrelationWithoutProofIsRefusedByAnalysis()
    {
        var inspection = new UnionType([
            shapes.Built.Interner.GetOrCreateTupleType([shapes.True, shapes.Integer]), shapes.Built.Interner.GetOrCreateTupleType([shapes.False, shapes.Text])]);
        var pattern = new TuplePattern(Node(), [], inspection, null, null) { CorrelatedInput = inspection };
        var expression = new IsPatternExpression(Node(), Literal(inspection), pattern, shapes.Boolean);
        var findings = shapes.Built.Analyze(new ResultAnalyzer(), expression);
        Assert.Contains(findings, finding => finding.Number == Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.TupleCorrelationUnproven.Number);
    }

    [Fact]
    public void AProvenErrorCannotBecomeIdentityThroughACopyButReassignmentInvalidatesThatFact()
    {
        var error = new LocalVariable("error", shapes.Text) { IsKnownResultError = true };
        var copy = new LocalVariable("copy", shapes.Text);
        var bind = new CatchAllPattern(Node(), shapes.Text, error);
        var known = new IsPatternExpression(Node(), Literal(shapes.Text, "failure"), bind, shapes.Boolean);
        var copied = new LocalDeclarationStatement(copy, new LocalReferenceExpression(Node(), error));
        var first = new ResultIdentityExpression(Node(3), new LocalReferenceExpression(Node(3), copy));
        var assigned = new AssignmentExpression(Node(), new LocalReferenceExpression(Node(), copy), Literal(shapes.Text, "plain"), shapes.Text);
        var second = new ResultIdentityExpression(Node(4), new LocalReferenceExpression(Node(4), copy));
        var body = Block(new IfStatement(known, Block(copied, new ExpressionStatement(first), new ExpressionStatement(assigned), new ExpressionStatement(second)), null));
        var findings = shapes.Built.Analyze(new ResultAnalyzer(), body);
        var finding = Assert.Single(findings);
        Assert.Equal(Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity.Number, finding.Number);
    }

    [Fact]
    public void AFreshResultMatchRetainsItsCarrierUntilTheBoundPayloadTransfers()
    {
        var resource = Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        resource.MethodsList.Add(new Method("Drop", shapes.Void, [], default) { DeclaringType = resource });
        var sourceType = shapes.Result(resource, shapes.Text);
        var source = new InvocationExpression(Node(), Literal(shapes.Integer), [], sourceType, null, null);
        var payload = new LocalVariable("token", resource);
        var returned = new LocalReferenceExpression(Node(), payload);
        var conditional = new IfStatement(shapes.Matches(source, resource, payload),
            Block(new ReturnStatement(returned, resource)), null);
        var plan = LocalLifetimes.Plan(Block(conditional));
        Assert.True(plan.Covers(source));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(source));
        Assert.Contains(plan.MarksAfter(returned), mark => ReferenceEquals(mark.Owner, source) && !mark.Owned);
    }

    private static IEnumerable<FlowBlock> Reachable(FlowBlock start)
    {
        var pending = new Stack<FlowBlock>();
        var seen = new HashSet<FlowBlock>();
        pending.Push(start);
        while(pending.TryPop(out var block))
        {
            if(!seen.Add(block))
            {
                continue;
            }

            yield return block;
            foreach(var next in block.Successors)
            {
                pending.Push(next);
            }
        }
    }
}