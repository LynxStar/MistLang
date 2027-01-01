using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class HeldOperandLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AFreshOperandIsHeldUntilTheLastLaterOperandThatMayThrowHasRun(string taker)
    {
        var fresh = f.New(1);
        var (statement, later) = Taking(taker, fresh, mayThrow: true);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal([new LifetimeMark(fresh, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Empty(plan.MarksAfter(fresh));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AFreshOperandNoLaterOperandCanAbandonIsNotHeld(string taker)
    {
        var fresh = f.New(1);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Taking(taker, fresh, mayThrow: false).Statement));

        Assert.False(plan.HoldsOperand(fresh));
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("direct", false)]
    [InlineData("switch", true)]
    [InlineData("coalesce", true)]
    public void AnOwnedArrayLiteralIsHeldAsAWholeOnlyAcrossALaterExit(string selection, bool propagates)
    {
        var array = Literal(f.New(1), f.New(2));
        var argument = selection switch
        {
            "direct" => array,
            "switch" => f.Selected("switch", array, Ref(f.Local("other", array.Type))),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), Ref(f.Local("optional", new UnionType([array.Type, f.Void]))), array, array.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(selection)),
        };
        var take = new Method("TakeArray", f.Void,
            [new Parameter("items", array.Type, new ParameterModifier(false, false, OwnershipKind.Owned)), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var shapes = new ResultModel();
        var result = shapes.Result(shapes.Integer, shapes.Text);
        Expression later = propagates ? shapes.Propagate(Ref(f.Local("outcome", result)), result) : HandBuiltModel.Literal(f.Int32, 2);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(f.Call(take, argument, later))));

        Assert.Equal(propagates, plan.HoldsOperand(array));
        Assert.False(plan.HoldsOperand(array.Elements[1]));
        Assert.Equal(propagates ? [new LifetimeMark(array, Owned: false, AtArgument: true)] : [], plan.MarksAfter(later, atArgument: true));
    }

    [Fact]
    public void AnIndirectResultWithoutAProjectedSignatureIsHeldForALoanOnly()
    {
        var factory = f.Local("factory", new FunctionType([], f.Token));
        var lent = new InvocationExpression(HandBuiltModel.Node(), Ref(factory), [], f.Token, null, []);
        var taken = new InvocationExpression(HandBuiltModel.Node(), Ref(factory), [], f.Token, null, []);
        var later = f.Call(f.Risky);
        var method = new Method("Use", f.Void,
            [Owned("loan", f.Token, OwnershipKind.Frozen), Owned("item", f.Token), new Parameter("n", f.Int32), new Parameter("k", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var call = f.Call(method, lent, taken, later, HandBuiltModel.Literal(f.Int32, 0));
        var graphs = new FlowGraphs();
        var body = new BodyHandoffs(graphs, HandBuiltModel.Block(Run(call)));

        Assert.Same(lent, Assert.Single(body.LoansAt(call)));
        var transfer = Assert.Single(body.At(call), item => ReferenceEquals(item.Value, taken));
        Assert.Same(later, transfer.Time.LastExit);
        Assert.Empty(transfer.Held(graphs));
    }

    [Fact]
    public void OnlyTheSelectedArrayCanBeOwedBeforeTheCallEnters()
    {
        var first = Literal(f.New(1));
        var otherElement = f.Call(f.Make);
        var second = Literal(otherElement);
        var choice = f.Selected("switch", first, second);
        var later = f.Call(f.Risky);
        var take = new Method("Take", f.Void, [Owned("items", first.Type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var call = f.Call(take, choice, later);
        var exits = new LifetimeExits();

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(call)), exits: exits);

        Assert.False(exits.Failure(otherElement)!.ContainsKey(first));
        Assert.False(plan.HoldsOperand(choice));
        foreach(var array in new[] { first, second })
        {
            Assert.Equal(Holding.Owned, exits.Failure(later)![array]);
            Assert.Equal(Holding.Unowned, exits.Failure(call)![array]);
        }
    }

    [Theory]
    [InlineData("made", true)]
    [InlineData("made", false)]
    [InlineData("returned", true)]
    [InlineData("default", true)]
    [InlineData("default", false)]
    [InlineData("wrapped", true)]
    [InlineData("wrapped", false)]
    [InlineData("wrappedSelection", true)]
    [InlineData("selectedWrapper", true)]
    [InlineData("selectedWrapper", false)]
    [InlineData("nestedWrapper", true)]
    [InlineData("array", true)]
    [InlineData("selected", true)]
    [InlineData("propagated", true)]
    [InlineData("propagated", false)]
    public void AFreshRelevantArgumentIsHeldOnlyAcrossALaterExit(string made, bool propagates)
    {
        var shapes = new ResultModel();
        var fresh = FreshRelevant(made, shapes);
        var later = Later(shapes, propagates);
        var argument = Argument(made, fresh, shapes);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(f.Call(Keeping(argument.Type), argument, later))));

        Assert.Equal(propagates, plan.HoldsOperand(fresh));
        Assert.Equal(propagates ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(later, atArgument: true));
        Assert.All(BodyWalker.DescendantsAndSelf(argument).OfType<Expression>(), part => Assert.Empty(plan.MarksAfter(part)));
    }

    [Theory]
    [InlineData("wrapped", true)]
    [InlineData("wrapped", false)]
    [InlineData("wrappedSelection", true)]
    [InlineData("wrappedSelection", false)]
    [InlineData("selectedWrapper", true)]
    [InlineData("selectedWrapper", false)]
    [InlineData("nestedWrapper", true)]
    public void AFreshLinearPayloadOfAnOwnedResultIsHeldOnlyAcrossALaterExit(string made, bool propagates)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1);
        var later = Later(shapes, propagates);
        var argument = Argument(made, fresh, shapes);
        var take = new Method("TakeResult", f.Void, [Owned("r", argument.Type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(f.Call(take, argument, later))));

        Assert.Equal(propagates, plan.HoldsOperand(fresh));
        Assert.Equal(propagates ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(later, atArgument: true));
        Assert.Empty(plan.MarksAfter(fresh));
    }

    [Theory]
    [InlineData("argument", true)]
    [InlineData("argument", false)]
    [InlineData("field", true)]
    [InlineData("field", false)]
    [InlineData("property", true)]
    [InlineData("property", false)]
    public void AFreshRelevantValueOfAConstructionIsHeldOnlyWhereALaterEntryPropagates(string position, bool propagates)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1, f.Shared);
        var count = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", Later(shapes, propagates), f.Int32);
        LookupResult member = position == "property"
            ? new PropertyResult(new Property("Kept", f.Shared, default)
            {
                DeclaringType = f.Box,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            }, f.Box, [])
            : new FieldResult(new Field("Kept", f.Shared, default, default) { DeclaringType = f.Box }, f.Box, []);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Kept", fresh, f.Shared, member: member);
        var constructor = new Constructor("Box", f.Box, [new Parameter("s", f.Shared)], default) { DeclaringType = f.Box };
        var creation = position == "argument"
            ? new NewExpression(HandBuiltModel.Node(), f.Box, [fresh], constructor, [count], [f.Shared])
            : new NewExpression(HandBuiltModel.Node(), f.Box, [], null, [entry, count], []);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(creation)));

        Assert.Equal(propagates, plan.HoldsOperand(fresh));
        Assert.Equal(propagates ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(fresh, atArgument: true));
    }

    [Fact]
    public void AFreshOperandLentToAFrozenParameterIsNotHeldAsAHandedOne()
    {
        var fresh = f.New(1);
        var glance = new Method("Glance", f.Void,
            [new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen)), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var call = f.Call(glance, fresh, f.Call(f.Risky));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(call)));

        Assert.False(plan.HoldsOperand(fresh));
        Assert.Empty(HeldOperands.Of(new FlowGraphs(), call));
    }

    [Fact]
    public void AFreshLeafOfASelectionIsHeldAndANamedOneStaysItsOwners()
    {
        var fresh = f.New(1);
        var spare = Ref(f.Local("spare", new UnionType([f.Token, f.Void])));
        var later = f.Call(f.Risky);
        var call = f.Call(f.Pair, new CoalesceExpression(HandBuiltModel.Node(), spare, fresh, f.Token), later);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(call)));

        Assert.Equal([fresh], HeldOperands.Of(new FlowGraphs(), call));
        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal([new LifetimeMark(fresh, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void EachFreshLeafOfASwitchIsHeldUntilTheLastLaterOperandThatMayThrowHasRun(string taker)
    {
        var first = f.New(1);
        var second = f.New(2);
        var (statement, later) = Taking(taker, f.Selected("switch", first, second), mayThrow: true);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(first));
        Assert.True(plan.HoldsOperand(second));
        Assert.Equal(
            [new LifetimeMark(first, Owned: false, AtArgument: true), new LifetimeMark(second, Owned: false, AtArgument: true)],
            plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AnOnlyArmsOwnBindingIsHeldWhereTheArmYieldsIt(string taker)
    {
        var binding = f.Local("selected", ownership: OwnershipKind.Owned);
        var yielded = Ref(binding);
        var single = new SwitchExpression(HandBuiltModel.Node(), f.New(1),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, binding), null, yielded)], f.Token);
        var (statement, later) = Taking(taker, single, mayThrow: true);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(yielded));
        Assert.Equal([new LifetimeMark(yielded, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Fact]
    public void ANamedLocalDeconstructedFromATupleIsHandedOnAtTheLastElementThatMayThrow()
    {
        var t = f.Local("t");
        var element = Ref(t);
        var later = f.Call(f.Risky);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(t, f.New(1)),
            new TupleDeconstructionStatement([f.Local("kept"), f.Local("n", f.Int32)], f.Tuple(element, later))));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Empty(plan.MarksAfter(element));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCallerOwesAHeldOperandsDropAtItsExitOnlyWhereItHoldsOne(bool mayThrow)
    {
        var fresh = f.New(1);
        var body = HandBuiltModel.Block(Taking("call", fresh, mayThrow).Statement);

        var exits = LocalLifetimes.Releases(new FlowGraphs(), body, member: null).ToList();

        Assert.Equal(mayThrow ? ["held operand"] : [], exits.Select(exit => exit.Name));
        Assert.All(exits, exit => Assert.Same(fresh.Node, exit.At));
    }

    private Expression FreshRelevant(string made, ResultModel shapes)
    {
        return made switch
        {
            "default" => new DefaultExpression(HandBuiltModel.Node(), f.RelevantStruct("S")),
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [f.New(1, f.Shared)], new ConstructedType(f.Model.Type("Array<,>"), [f.Shared])),
            "propagated" => shapes.Propagate(Ref(f.Local("made", shapes.Result(f.Shared, shapes.Text))), shapes.Result(shapes.Integer, shapes.Text)),
            _ => f.New(1, f.Shared),
        };
    }

    private Expression Argument(string made, Expression fresh, ResultModel shapes)
    {
        return made switch
        {
            "selected" => selectValue(fresh),
            "wrapped" => wrap(fresh),
            "wrappedSelection" => wrap(selectValue(fresh)),
            "selectedWrapper" => selectValue(wrap(fresh)),
            "nestedWrapper" => selectValue(selectValue(wrap(fresh))),
            _ => fresh,
        };

        Expression selectValue(Expression value)
        {
            return f.Selected("switch", value, Ref(f.Local("other", value.Type)));
        }

        Expression wrap(Expression value)
        {
            return new ResultConstructionExpression(HandBuiltModel.Node(), value, shapes.Result(value.Type, shapes.Text), ResultCase.Success);
        }
    }

    private Expression Later(ResultModel shapes, bool propagates)
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        return propagates ? shapes.Propagate(Ref(f.Local("outcome", result)), result) : HandBuiltModel.Literal(f.Int32, 2);
    }

    private Method Keeping(IMistType type)
    {
        return new Method("Keep", f.Void, [new Parameter("s", type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private (Statement Statement, Expression Later) Taking(string taker, Expression fresh, bool mayThrow)
    {
        var box = HandBuiltModel.Class("Crate");
        var constructor = new Constructor("Crate", box, [new Parameter("t", f.Token), new Parameter("n", f.Int32)], default) { DeclaringType = box };
        var number = mayThrow ? f.Call(f.Risky) : (Expression)HandBuiltModel.Literal(f.Int32, 2);
        var token = mayThrow ? f.Call(f.Make) : (Expression)Ref(f.Local("spare"));
        return taker switch
        {
            "call" => (Run(f.Call(f.Pair, fresh, number)), number),
            "construction" => (Run(new NewExpression(HandBuiltModel.Node(), box, [fresh, number], constructor, [], [f.Token, f.Int32])), number),
            "array" => (Declare(f.Local("all", Array()), Literal(fresh, token)), token),
            _ => (new TupleDeconstructionStatement([f.Local("kept"), f.Local("n", f.Int32)], f.Tuple(fresh, number)), number),
        };
    }

    private ConstructedType Array()
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
    }

    private ArrayLiteralExpression Literal(params Expression[] elements)
    {
        return new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, elements, Array());
    }
}