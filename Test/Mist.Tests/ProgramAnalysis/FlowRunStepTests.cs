using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FlowTrace;
using static Mist.Tests.Helpers.HandBuiltModel;
using Kind = Mist.ProgramAnalysis.Flow.FlowStepKind;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowRunStepTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AConstructionRunsAfterItsArgumentsAndBeforeItsEntriesAndOnlyWhereItHasEntries()
    {
        var argument = Literal(f.Int32, 1L);
        var value = Literal(f.Int32, 2L);
        var entry = new ObjectInitializerAssignment(Node(), "First", value, f.Int32);
        var creation = new NewExpression(Node(), f.Holder, [argument], null, [entry], [f.Int32]);
        var bare = f.New(3);
        var first = new ExpressionStatement(creation);
        var second = new ExpressionStatement(bare);
        var body = Block(first, second);

        Shows(Along(FlowGraphBuilder.Build(body)),
            (Kind.Evaluate, argument), (Kind.Run, creation), (Kind.Evaluate, value), (Kind.Evaluate, entry), (Kind.Evaluate, creation),
            (Kind.End, first), (Kind.Evaluate, bare), (Kind.End, second), (Kind.Leave, body));
    }

    [Fact]
    public void ACompoundAssignmentRunsAfterItsTargetsPartsAndBeforeItsValue()
    {
        var receiver = f.Call(f.Make);
        var target = new MemberAccessExpression(Node(), receiver, "Count", f.Int32);
        var value = Literal(f.Int32, 2L);
        var compound = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None);

        Shows(Along(FlowGraphBuilder.Build(compound)),
            (Kind.Evaluate, receiver), (Kind.Run, compound), (Kind.Evaluate, value), (Kind.Evaluate, compound), (Kind.End, compound));
    }

    [Fact]
    public void ACoalescingAssignmentRunsAfterItsTargetsStepsAndBeforeItsPathsSplitAndAPlainOneNeverRuns()
    {
        var receiver = f.Call(f.Make);
        var target = new MemberAccessExpression(Node(), receiver, "Count", f.Int32);
        var value = Literal(f.Int32, 2L);
        var coalescing = new AssignmentExpression(Node(), target, value, f.Int32, isCoalescing: true);
        var plain = LifetimeFragments.Assign(f.Local("total", f.Int32), Literal(f.Int32, 3L));
        var graph = FlowGraphBuilder.Build(coalescing);

        Shows(Along(graph, 0), (Kind.Evaluate, receiver), (Kind.Evaluate, target), (Kind.Run, coalescing), (Kind.End, coalescing));
        Shows(Along(graph, 1),
            (Kind.Evaluate, receiver), (Kind.Evaluate, target), (Kind.Run, coalescing), (Kind.Evaluate, value), (Kind.Evaluate, coalescing), (Kind.End, coalescing));
        Shows(Along(FlowGraphBuilder.Build(plain)), (Kind.Evaluate, plain), (Kind.End, plain));
    }

    [Theory]
    [InlineData("compound")]
    [InlineData("prefix")]
    [InlineData("postfix")]
    public void AConditionalReceiverSkipsLaterAccessesIndexAndUpdate(string update)
    {
        var receiver = f.Call(f.Make);
        var first = new MemberAccessExpression(Node(), receiver, "Next", f.Holder, isConditional: true);
        var items = new MemberAccessExpression(Node(), first, "Items", f.Holder);
        var offset = f.Call(f.Risky);
        var target = new IndexExpression(Node(), items, offset, f.Int32);
        var value = Literal(f.Int32, 1L);
        var form = update switch
        {
            "prefix" => IncrementForm.Prefix,
            "postfix" => IncrementForm.Postfix,
            _ => IncrementForm.None,
        };
        var kind = form == IncrementForm.Prefix ? BinaryOperatorKind.Subtract : BinaryOperatorKind.Add;
        var compound = new CompoundAssignmentExpression(Node(), target, kind, value, f.Int32, null, form);
        var graph = FlowGraphBuilder.Build(compound);

        Shows(Along(graph, 0), (Kind.Evaluate, receiver), (Kind.AssumePresence, receiver),
            (Kind.Evaluate, first), (Kind.Evaluate, items), (Kind.Evaluate, offset), (Kind.Run, compound),
            (Kind.Evaluate, value), (Kind.Evaluate, compound), (Kind.End, compound));
        var skipped = Along(graph, 1);
        Shows(skipped, (Kind.Evaluate, receiver), (Kind.AssumePresence, receiver), (Kind.End, compound));
        Assert.DoesNotContain(skipped, step => step.Kind == Kind.Evaluate
            && (ReferenceEquals(step.Node, first) || ReferenceEquals(step.Node, items) || ReferenceEquals(step.Node, offset)
                || ReferenceEquals(step.Node, value) || ReferenceEquals(step.Node, compound)));
    }

    [Fact]
    public void TupleTargetPartsRunOnceFromLeftToRightBeforeTheValue()
    {
        var receiver = f.Call(f.Make);
        var field = new MemberAccessExpression(Node(), receiver, "Count", f.Int32);
        var array = LifetimeFragments.Ref(f.Local("array"));
        var offset = f.Call(f.Risky);
        var indexed = new IndexExpression(Node(), array, offset, f.Int32);
        var nestedType = OwnedSlotFragments.Tuple(f.Int32, f.Int32);
        var spare = LifetimeFragments.Ref(f.Local("spare", f.Int32));
        var nested = OwnedSlotFragments.Literal(nestedType, indexed, spare);
        var targets = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(f.Int32, nestedType), field, nested);
        var value = OwnedSlotFragments.Call(OwnedSlotFragments.Static("GetValues", targets.Type));
        var assignment = new AssignmentExpression(Node(), targets, value, targets.Type);

        Shows(Along(FlowGraphBuilder.Build(assignment)),
            (Kind.Evaluate, receiver), (Kind.Evaluate, array), (Kind.Evaluate, offset),
            (Kind.Evaluate, value), (Kind.Evaluate, assignment), (Kind.End, assignment));
    }

    [Fact]
    public void AWithBlockRunsAfterItsValueAndBeforeItsBinding()
    {
        var value = f.New(1);
        var inner = Block();
        var installation = LifetimeFragments.With(value, inner, f.Local("held"));
        var body = Block(installation);

        Shows(Along(FlowGraphBuilder.Build(body)),
            (Kind.Evaluate, value), (Kind.Run, installation), (Kind.Introduce, installation), (Kind.Leave, inner), (Kind.Leave, body));
    }

    [Fact]
    public void APropertySubpatternRunsBeforeThePatternItHolds()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("holder", f.Holder));
        var part = new CatchAllPattern(Node(), f.Token, f.Local("part"));
        var member = new PropertySubpattern(Node(), "First", part, f.Token, null!);
        var test = new IsPatternExpression(Node(), scrutinee, new PropertyPattern(Node(), f.Holder, [member]), f.Boolean);

        Shows(Along(FlowGraphBuilder.Build(test), 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, member), (Kind.Bind, part), (Kind.End, test));
    }

    [Fact]
    public void EveryTupleElementRunsBeforeItsOwnSteps()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("pair"));
        var named = new CatchAllPattern(Node(), f.Int32, f.Local("left", f.Int32));
        var discarded = new CatchAllPattern(Node(), f.Int32, null);
        var pair = f.Model.Interner.GetOrCreateTupleType([f.Int32, f.Int32]);
        var tuple = new TuplePattern(Node(), [named, discarded], pair, null, null);
        var test = new IsPatternExpression(Node(), scrutinee, tuple, f.Boolean);
        var steps = Along(FlowGraphBuilder.Build(test));
        var elements = steps.Select(step => step.Node).OfType<TupleElement>().ToList();

        Assert.Equal([new TupleElement(tuple, 0), new TupleElement(tuple, 1)], elements);
        Shows(steps,
            (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, elements[0]), (Kind.Bind, named), (Kind.Run, elements[1]), (Kind.End, test));
    }

    [Fact]
    public void AListPatternRunsBeforeItsElementsAndAnElementRunsOnlyWhereItTestsOrBinds()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("items"));
        var first = new CatchAllPattern(Node(), f.Int32, f.Local("first", f.Int32));
        var discarded = new ListPatternElement(new CatchAllPattern(Node(), f.Int32, null), IsSlice: false, f.Int32);
        var bound = new ListPatternElement(first, IsSlice: false, f.Int32);
        var rest = new ListPatternElement(null, IsSlice: true, null);
        var list = new ListPattern(Node(), [discarded, bound, rest], f.Token);
        var test = new IsPatternExpression(Node(), scrutinee, list, f.Boolean);
        var graph = FlowGraphBuilder.Build(test);

        Shows(Along(graph, 0), (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, list), (Kind.Run, bound), (Kind.Bind, first), (Kind.End, test));
        Shows(Along(graph, 1), (Kind.Evaluate, scrutinee), (Kind.Run, test), (Kind.Run, list), (Kind.End, test));
    }

    [Fact]
    public void ASwitchArmRunsWhereItIsReachedAndEndsWhereItIsChosenOrPassedOver()
    {
        var scrutinee = LifetimeFragments.Ref(f.Local("x"));
        var typed = new TypeTestPattern(Node(), f.Token, f.Local("n"));
        var guard = f.Condition();
        var one = Literal(f.Int32, 1L);
        var two = Literal(f.Int32, 2L);
        var chosen = new SwitchArm(Node(), typed, guard, one);
        var fallback = new SwitchArm(Node(), new CatchAllPattern(Node(), f.Token, null), null, two);
        var choice = new SwitchExpression(Node(), scrutinee, [chosen, fallback], f.Int32);
        var graph = FlowGraphBuilder.Build(choice);

        Shows(Along(graph, 0, 0),
            (Kind.Evaluate, scrutinee), (Kind.Run, chosen), (Kind.Bind, typed), (Kind.End, guard), (Kind.Evaluate, one), (Kind.End, chosen), (Kind.End, choice));
        Shows(Along(graph, 0, 1),
            (Kind.Evaluate, scrutinee), (Kind.Run, chosen), (Kind.Bind, typed), (Kind.End, guard), (Kind.End, chosen),
            (Kind.Run, fallback), (Kind.Evaluate, two), (Kind.End, fallback), (Kind.End, choice));
        Shows(Along(graph, 1),
            (Kind.Evaluate, scrutinee), (Kind.Run, chosen), (Kind.End, chosen),
            (Kind.Run, fallback), (Kind.Evaluate, two), (Kind.End, fallback), (Kind.End, choice));
    }

    [Fact]
    public void AForEachRunsOnceBeforeItsFirstRoundAndEndsAtItsExitAndOnEveryEarlyExit()
    {
        var collection = LifetimeFragments.Ref(f.Local("items"));
        var stop = new BreakStatement();
        var stopping = Block(stop);
        var check = f.If(stopping);
        var round = Block(check);
        var loop = new ForEachStatement(f.Local("item"), collection, round);
        var body = Block(loop);
        var graph = FlowGraphBuilder.Build(body);

        Shows(Along(graph, 0, 1, 1),
            (Kind.Evaluate, collection), (Kind.Run, loop), (Kind.Introduce, loop), (Kind.End, check.Condition), (Kind.End, check),
            (Kind.Leave, round), (Kind.End, loop), (Kind.Leave, body));
        Shows(Along(graph, 0, 0),
            (Kind.Evaluate, collection), (Kind.Run, loop), (Kind.Introduce, loop), (Kind.End, check.Condition), (Kind.Evaluate, stop),
            (Kind.Leave, stopping), (Kind.End, check), (Kind.Leave, round), (Kind.End, loop), (Kind.End, loop), (Kind.Leave, body));
    }
}