using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class UnknownMemberResultFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly MemberType box;
    private readonly LocalVariable n;

    public UnknownMemberResultFlowTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        box = HandBuiltSlots.Generic(new AbstractType("IBox<>", "Probe", new Scope(null), null, null), "K", slots.ZeroOrPositive);
        n = new LocalVariable("n", slots.ZeroOrPositive);
    }

    [Theory]
    [InlineData("method", false, false)]
    [InlineData("method", true, false)]
    [InlineData("method", true, true)]
    [InlineData("property", true, false)]
    [InlineData("generic method", true, false)]
    [InlineData("closing", true, false)]
    [InlineData("abstract closing", false, false)]
    [InlineData("abstract closing", true, false)]
    [InlineData("abstract closing", true, true)]
    public void AVarKeepsTheEvaluatedReceiversSlotAcrossAGuard(string shape, bool viaAbstract, bool inherited)
    {
        var (receiver, declaring) = Receiver(viaAbstract, inherited);
        var result = Result(receiver, declaring, shape);
        var a = new LocalVariable("a", result.Type);

        Assert.Empty(Analyze(HandBuiltSlots.Declare(a, result), Guard(receiver, Pair(a, shape))));
    }

    [Theory]
    [InlineData("abstract closing", false, false)]
    [InlineData("abstract closing", true, false)]
    [InlineData("abstract closing", false, true)]
    [InlineData("abstract closing", true, true)]
    [InlineData("closing", false, false)]
    [InlineData("closing", true, false)]
    [InlineData("closing", false, true)]
    [InlineData("closing", true, true)]
    public void ADeclaredClosingKeepsTheMemberResultSlot(string shape, bool later, bool literal)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false, literal ? slots.Literal(20) : UnknownType.Instance);
        var result = Result(receiver, declaring, shape, closedSlot: literal ? slots.Literal(20) : null);
        var capture = CaptureSlot(receiver);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = new LocalDeclarationStatement(local, later ? null : result) { Captures = [capture] };
        var check = Guard(receiver, Pair(local, shape));
        Statement[] body = later ? [declaration, Store(local, result), check] : [declaration, check];

        Assert.Empty(Analyze(body));
    }

    [Theory]
    [InlineData("abstract closing", false, null)]
    [InlineData("closing", false, null)]
    [InlineData("abstract closing", true, null)]
    [InlineData("closing", true, null)]
    [InlineData("abstract closing", true, true)]
    [InlineData("closing", true, true)]
    [InlineData("abstract closing", true, false)]
    [InlineData("closing", true, false)]
    public void AJoinedClosingKeepsTheReceiverEqualityOnTheReachingPaths(string shape, bool replaceReceiver, bool? selectOriginal)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var capture = CaptureSlot(receiver);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = new LocalDeclarationStatement(local, null) { Captures = [capture] };
        var choose = new LocalVariable("choose", slots.Refinements.Built.Type("Boolean"));
        var other = new LocalVariable("other", receiver.Type);
        var first = Store(local, Result(receiver, declaring, shape));
        var second = Store(local, Result(receiver, declaring, shape));
        var otherwise = replaceReceiver ? HandBuiltModel.Block(second, Write(receiver, other)) : HandBuiltModel.Block(second);
        var branch = new IfStatement(HandBuiltRefinements.Read(choose), HandBuiltModel.Block(first), otherwise);

        var check = Guard(receiver, Pair(local, shape));
        var selected = selectOriginal switch
        {
            true => HandBuiltRefinements.If(HandBuiltRefinements.Read(choose), check),
            false => HandBuiltRefinements.If(slots.Refinements.Not(HandBuiltRefinements.Read(choose)), check),
            null => check,
        };
        var found = Analyze(declaration, branch, selected);

        AssertReceiverEquality(found, replaceReceiver && selectOriginal != true);
    }

    [Theory]
    [InlineData("abstract closing", true)]
    [InlineData("abstract closing", false)]
    [InlineData("closing", true)]
    [InlineData("closing", false)]
    public void ASelectedBranchKeepsTheSlotItAloneObserves(string shape, bool selectObserved)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        CheckSelectedBranch(() => HandBuiltRefinements.Read(receiver), declaring, shape, selectObserved);
    }

    [Theory]
    [InlineData("abstract closing", true, false)]
    [InlineData("abstract closing", false, false)]
    [InlineData("closing", true, false)]
    [InlineData("closing", false, false)]
    [InlineData("abstract closing", true, true)]
    [InlineData("closing", true, true)]
    public void ASelectedBranchKeepsTheSlotOfAReadonlyReceiverItAloneObserves(string shape, bool selectObserved, bool nested)
    {
        var positive = slots.Refinements.Refine(slots.Int, ComparisonKind.GreaterThan, 0L, "PositiveInt");
        var receiver = Receiver(viaAbstract: true, inherited: false, new RefinementArgument(slots.Int, positive, slots.ZeroOrPositive));
        var holder = HandBuiltModel.Class("Holder");
        var source = new Field("Source", receiver.Receiver.Type, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = holder };
        var container = HandBuiltModel.Class("Container");
        var field = new Field("Holder", holder, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = container };
        var root = nested ? new LocalVariable("container", container) : new LocalVariable("holder", holder);
        Expression readReceiver()
        {
            var owner = HandBuiltRefinements.Read(root);
            return ReadField(nested ? ReadField(owner, field) : owner, source);
        }

        CheckSelectedBranch(readReceiver, receiver.Declaring, shape, selectObserved);
    }

    private void CheckSelectedBranch(Func<Expression> receiver, MemberType declaring, string shape, bool selectObserved)
    {
        var other = new LocalVariable("other", slots.Closed(declaring, UnknownType.Instance));
        var choose = new LocalVariable("choose", slots.Refinements.Bool);
        var capture = CaptureSlot(other);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = new LocalDeclarationStatement(local, null) { Captures = [capture] };
        var unequal = slots.Refinements.Binary(SlotOf(receiver(), declaring.TypeParametersList[0]), BinaryOperatorKind.NotEqual, SlotOf(other));
        var leave = HandBuiltRefinements.If(unequal, new ReturnStatement(null, null));
        var branch = new IfStatement(HandBuiltRefinements.Read(choose),
            HandBuiltModel.Block(leave, Store(local, Result(receiver(), declaring, shape))),
            HandBuiltModel.Block(Store(local, Result(other, declaring, shape))));

        var selected = HandBuiltRefinements.Read(choose);
        var condition = selectObserved ? selected : (Expression)slots.Refinements.Not(selected);
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, SlotOf(receiver(), declaring.TypeParametersList[0]));
        var check = HandBuiltRefinements.If(condition, HandBuiltRefinements.If(equal, Pair(local, shape)));

        AssertReceiverEquality(Analyze(declaration, branch, check), !selectObserved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotReadAfterAJoinKnowsItsDeclaredBounds(bool refined)
    {
        var positive = slots.Refinements.Refine(slots.Int, ComparisonKind.GreaterThan, 0L, "PositiveInt");
        var closing = refined ? (IMistType)new RefinementArgument(slots.Int, positive, slots.ZeroOrPositive) : UnknownType.Instance;
        var (receiver, _) = Receiver(viaAbstract: true, inherited: false, closing);
        var choose = new LocalVariable("choose", slots.Refinements.Bool);
        var target = refined ? positive : slots.ZeroOrPositive;
        var observe = HandBuiltRefinements.If(HandBuiltRefinements.Read(choose), HandBuiltRefinements.Evaluate(SlotOf(receiver)));
        var take = HandBuiltRefinements.Evaluate(slots.Refinements.Call(SlotOf(receiver), target));

        Assert.Empty(Analyze(observe, take));
    }

    [Theory]
    [InlineData("abstract closing", "assign")]
    [InlineData("closing", "assign")]
    [InlineData("abstract closing", "guarded assignment")]
    [InlineData("closing", "guarded assignment")]
    [InlineData("abstract closing", "replace")]
    [InlineData("closing", "replace")]
    public void ALoopKeepsTheReceiverEqualityEstablishedAtEntryAndOnTheBackEdge(string shape, string action)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var capture = CaptureSlot(receiver);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = HandBuiltSlots.Declare(local, Result(receiver, declaring, shape), capture);
        var other = new LocalVariable("other", receiver.Type);
        var index = new LocalVariable("i", slots.Int);
        var condition = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.LessThan, slots.Refinements.Literal(2));
        var next = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.Add, slots.Refinements.Literal(1), slots.Int);
        var step = HandBuiltRefinements.Assign(HandBuiltRefinements.Read(index), next);
        var equal = slots.Refinements.Binary(SlotOf(other), BinaryOperatorKind.Equal, SlotOf(receiver));
        var body = action switch
        {
            "assign" => Store(local, Result(receiver, declaring, shape)),
            "guarded assignment" => HandBuiltRefinements.If(equal, Store(local, Result(other, declaring, shape))),
            _ => Write(receiver, other),
        };
        var loop = new ForStatement(new LocalDeclarationStatement(index, slots.Refinements.Literal(0)), condition, step, HandBuiltModel.Block(body));

        var found = Analyze(declaration, loop, Guard(receiver, Pair(local, shape)));

        AssertReceiverEquality(found, action == "replace");
    }

    [Theory]
    [InlineData("abstract closing", true)]
    [InlineData("abstract closing", false)]
    [InlineData("closing", true)]
    [InlineData("closing", false)]
    public void ALoopKeepsTheReadonlyReceiverEqualityOnlyWhenEveryIterationProvesIt(string shape, bool reestablish)
    {
        var positive = slots.Refinements.Refine(slots.Int, ComparisonKind.GreaterThan, 0L, "PositiveInt");
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false, new RefinementArgument(slots.Int, positive, slots.ZeroOrPositive));
        var holder = HandBuiltModel.Class("Holder");
        var source = new Field("Source", receiver.Type, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = holder };
        var current = new LocalVariable("holder", holder);
        var replacement = new LocalVariable("replacement", holder);
        var other = new LocalVariable("other", receiver.Type);
        var slot = declaring.TypeParametersList[0];
        var capture = CaptureSlot(other);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var index = new LocalVariable("i", slots.Int);
        var condition = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.LessThan, slots.Refinements.Literal(2));
        var next = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.Add, slots.Refinements.Literal(1), slots.Int);
        var step = HandBuiltRefinements.Assign(HandBuiltRefinements.Read(index), next);

        Expression sourceOf(LocalVariable owner)
        {
            return ReadField(HandBuiltRefinements.Read(owner), source);
        }

        Statement leaveUnlessEqual(LocalVariable owner)
        {
            var unequal = slots.Refinements.Binary(SlotOf(sourceOf(owner), slot), BinaryOperatorKind.NotEqual, SlotOf(other));
            return HandBuiltRefinements.If(unequal, new ReturnStatement(null, null));
        }

        var declaration = HandBuiltSlots.Declare(local, Result(sourceOf(current), declaring, shape), capture);
        var update = Write(current, replacement);
        var body = reestablish
            ? HandBuiltModel.Block(leaveUnlessEqual(replacement), update, Store(local, Result(sourceOf(current), declaring, shape)))
            : HandBuiltModel.Block(update);
        var loop = new ForStatement(new LocalDeclarationStatement(index, slots.Refinements.Literal(0)), condition, step, body);
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, SlotOf(sourceOf(current), slot));

        AssertReceiverEquality(Analyze(leaveUnlessEqual(current), declaration, loop, HandBuiltRefinements.If(equal, Pair(local, shape))), !reestablish);
    }

    [Theory]
    [InlineData("abstract closing", true, true)]
    [InlineData("closing", true, true)]
    [InlineData("abstract closing", false, true)]
    [InlineData("closing", false, true)]
    [InlineData("abstract closing", false, false)]
    [InlineData("closing", false, false)]
    public void ALoopCarriesSlotEqualityProvenByOrderingGuards(string shape, bool namesCurrent, bool hasUpperGuard)
    {
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "SlotRange");
        var closing = new RefinementArgument(slots.Int, range, slots.ZeroOrPositive);
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false, closing);
        var holder = HandBuiltModel.Class("Holder");
        var source = new Field("Source", receiver.Type, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = holder };
        var current = new LocalVariable("holder", holder);
        var replacement = new LocalVariable("replacement", holder);
        var other = new LocalVariable("other", slots.Closed(declaring, UnknownType.Instance));
        var slot = declaring.TypeParametersList[0];

        MemberAccessExpression readSlot(LocalVariable owner)
        {
            return SlotOf(ReadField(HandBuiltRefinements.Read(owner), source), slot);
        }

        Statement leaveIf(LocalVariable owner, BinaryOperatorKind comparison)
        {
            var condition = slots.Refinements.Binary(readSlot(owner), comparison, SlotOf(other));
            return HandBuiltRefinements.If(condition, new ReturnStatement(null, null));
        }

        var capture = namesCurrent
            ? new SlotCapture("holder.Source.N", slots.ZeroOrPositive, slots.Int, readSlot(current), 1)
            : CaptureSlot(other);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = HandBuiltSlots.Declare(local, Result(other, declaring, shape), capture);
        var body = new List<Statement> { leaveIf(replacement, BinaryOperatorKind.LessThan) };
        if(hasUpperGuard)
        {
            body.Add(leaveIf(replacement, BinaryOperatorKind.GreaterThan));
        }

        body.Add(Write(current, replacement));
        body.Add(Store(local, Result(other, declaring, shape)));
        var index = new LocalVariable("i", slots.Int);
        var condition = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.LessThan, slots.Refinements.Literal(5));
        var next = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.Add, slots.Refinements.Literal(1), slots.Int);
        var step = HandBuiltRefinements.Assign(HandBuiltRefinements.Read(index), next);
        var loop = new ForStatement(new LocalDeclarationStatement(index, slots.Refinements.Literal(0)), condition, step, HandBuiltModel.Block([.. body]));
        var equal = slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, readSlot(current));
        var found = Analyze(leaveIf(current, BinaryOperatorKind.LessThan), leaveIf(current, BinaryOperatorKind.GreaterThan),
            declaration, loop, HandBuiltRefinements.If(equal, Pair(local, shape)));

        AssertReceiverEquality(found, !hasUpperGuard);
    }

    [Theory]
    [InlineData("abstract closing")]
    [InlineData("closing")]
    public void ALoopKeepsTheDeclaredBoundsOfAnObservedReadonlyReceiverSlot(string shape)
    {
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "SlotRange");
        var closing = new RefinementArgument(slots.Int, range, slots.ZeroOrPositive);
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false, closing);
        var holder = HandBuiltModel.Class("Holder");
        var source = new Field("Source", receiver.Type, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = holder };
        var current = new LocalVariable("holder", holder);
        var replacement = new LocalVariable("replacement", holder);
        var index = new LocalVariable("i", slots.Int);
        var condition = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.LessThan, slots.Refinements.Literal(5));
        var next = slots.Refinements.Binary(HandBuiltRefinements.Read(index), BinaryOperatorKind.Add, slots.Refinements.Literal(1), slots.Int);
        var step = HandBuiltRefinements.Assign(HandBuiltRefinements.Read(index), next);
        var before = Result(ReadField(HandBuiltRefinements.Read(current), source), declaring, shape, closedSlot: closing);
        var after = Result(ReadField(HandBuiltRefinements.Read(current), source), declaring, shape, closedSlot: closing);
        var body = HandBuiltModel.Block(Write(current, replacement), HandBuiltSlots.Declare(new LocalVariable("after", after.Type), after));
        var loop = new ForStatement(new LocalDeclarationStatement(index, slots.Refinements.Literal(0)), condition, step, body);
        var read = SlotOf(ReadField(HandBuiltRefinements.Read(current), source), declaring.TypeParametersList[0]);
        var take = HandBuiltRefinements.Evaluate(slots.Refinements.Call(read, range));

        Assert.Empty(Analyze(HandBuiltSlots.Declare(new LocalVariable("before", before.Type), before), loop, take));
    }

    [Theory]
    [InlineData("abstract closing", false)]
    [InlineData("closing", false)]
    [InlineData("abstract closing", true)]
    [InlineData("closing", true)]
    public void ASwitchResultKeepsTheReceiverEqualityEstablishedOnEachArm(string shape, bool differentReceiver)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var choose = new LocalVariable("choose", slots.Refinements.Bool);
        var other = new LocalVariable("other", receiver.Type);
        var first = Result(receiver, declaring, shape);
        var second = Result(differentReceiver ? other : receiver, declaring, shape);
        var node = HandBuiltModel.Node();
        var choice = new SwitchExpression(node, HandBuiltRefinements.Read(choose),
            [new SwitchArm(node, slots.Refinements.Compare(choose.Type, ComparisonKind.Equal, true), null, first),
                new SwitchArm(node, new CatchAllPattern(node, choose.Type, null), null, second)], first.Type);
        var capture = CaptureSlot(receiver);
        var local = new LocalVariable("a", differentReceiver ? choice.Type : Typed(Holding(shape), capture.Value));
        var declaration = differentReceiver ? HandBuiltSlots.Declare(local, choice) : HandBuiltSlots.Declare(local, choice, capture);

        var found = Analyze(declaration, Guard(receiver, Pair(local, shape)));

        AssertReceiverEquality(found, differentReceiver);
    }

    private static void AssertReceiverEquality(IReadOnlyList<Diagnostic> found, bool refused)
    {
        if(refused)
        {
            Assert.Equal("MIST0626", Assert.Single(found).Number.Value);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [InlineData("abstract closing", false)]
    [InlineData("abstract closing", true)]
    [InlineData("closing", false)]
    [InlineData("closing", true)]
    public void ADeclaredClosingOverAnotherReceiverNeedsAnEqualityProof(string shape, bool guarded)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var other = new LocalVariable("other", receiver.Type);
        var capture = CaptureSlot(other);
        var result = Result(receiver, declaring, shape);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = HandBuiltSlots.Declare(local, result, capture);
        var knownEqual = slots.Refinements.Binary(SlotOf(other), BinaryOperatorKind.Equal, SlotOf(receiver));

        var found = Analyze(guarded ? HandBuiltRefinements.If(knownEqual, declaration, Guard(other, Pair(local, shape))) : declaration);

        if(guarded)
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.Equal("MIST0626", Assert.Single(found).Number.Value);
        }
    }

    [Theory]
    [InlineData("abstract closing")]
    [InlineData("closing")]
    public void ADeclaredClosingKeepsTheSlotReadBeforeTheReceiverWasReplaced(string shape)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var other = new LocalVariable("other", receiver.Type);
        var capture = CaptureSlot(receiver);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var declaration = HandBuiltSlots.Declare(local, Result(receiver, declaring, shape), capture);

        var found = Analyze(declaration, Write(receiver, other), Guard(receiver, Pair(local, shape)));

        Assert.Equal("MIST0626", Assert.Single(found).Number.Value);
    }

    [Theory]
    [InlineData("abstract closing", false)]
    [InlineData("abstract closing", true)]
    [InlineData("closing", false)]
    [InlineData("closing", true)]
    public void AGuardMustProveTheSavedResultFitsTheSameSlotValue(string shape, bool replaced)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var other = new LocalVariable("other", receiver.Type);
        var result = Result(receiver, declaring, shape);
        var before = new LocalVariable("before", result.Type);
        var capture = CaptureSlot(other);
        var local = new LocalVariable("a", Typed(Holding(shape), capture.Value));
        var guarded = slots.Refinements.Binary(SlotOf(other), BinaryOperatorKind.Equal, SlotOf(receiver));
        var declaration = new LocalDeclarationStatement(local, null) { Captures = [capture] };

        var assignment = HandBuiltRefinements.If(guarded, Write(local, before));
        var save = HandBuiltSlots.Declare(before, result);
        if(replaced)
        {
            Assert.Equal("MIST0626", Assert.Single(Analyze(declaration, save, Write(receiver, other), assignment)).Number.Value);
        }
        else
        {
            Assert.Empty(Analyze(declaration, save, assignment));
        }
    }

    [Theory]
    [InlineData("abstract closing")]
    [InlineData("closing")]
    public void AFieldInitializerUsesTheSlotCapturedByItsCreation(string shape)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: false);
        var capture = CaptureSlot(receiver);
        var store = HandBuiltSlots.Generic(HandBuiltModel.Class("Store<>"), "N", slots.ZeroOrPositive);
        var field = new Field("Held", Typed(Holding(shape), store.TypeParametersList[0]), default, new MemberModifiers()) { DeclaringType = store };
        var result = Result(receiver, declaring, shape);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, result, Typed(Holding(shape), capture.Value),
            member: new FieldResult(field, store, []));
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(store, capture.Value), [], null, [entry], []) { Captures = [capture] };

        Assert.Empty(Analyze(HandBuiltRefinements.Evaluate(creation)));
    }

    [Theory]
    [InlineData("unguarded")]
    [InlineData("write result")]
    [InlineData("write receiver")]
    public void AVarCannotSupplyAnEqualityAfterItsEvidenceIsLost(string change)
    {
        var (receiver, declaring) = Receiver(viaAbstract: true, inherited: true);
        var result = Result(receiver, declaring, "method");
        var a = new LocalVariable("a", result.Type);
        var b = new LocalVariable("b", result.Type);
        var other = new LocalVariable("other", receiver.Type);
        var verify = Pair(a, "method");
        var body = new List<Statement> { HandBuiltSlots.Declare(a, result) };
        if(change == "write result")
        {
            body.Add(Write(a, b));
        }
        else if(change == "write receiver")
        {
            body.Add(Write(receiver, other));
        }

        body.Add(change == "unguarded" ? verify : Guard(receiver, verify));

        Assert.Equal("MIST0626", Assert.Single(Analyze([.. body])).Number.Value);
    }

    [Theory]
    [InlineData("result", false, true)]
    [InlineData("result", false, false)]
    [InlineData("result", true, true)]
    [InlineData("result", true, false)]
    [InlineData("argument", false, true)]
    [InlineData("argument", false, false)]
    [InlineData("argument", true, true)]
    [InlineData("argument", true, false)]
    public void ACallThroughOneOfTwoClosingsIsProvenByItsSelectedSlotOnly(string site, bool viaMiddle, bool guardSelected)
    {
        var root = HandBuiltSlots.Generic(new AbstractType("IBase<>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        var middle = HandBuiltSlots.Generic(new AbstractType("IMiddle<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive);
        var leaf = HandBuiltSlots.Generic(new AbstractType("ILeaf<>", "Probe", new Scope(null), null, null), "A", slots.ZeroOrPositive);
        var first = leaf.TypeParametersList[0];
        var second = new TypeParameter("B", 1, leaf.Scope, leaf) { IsDependent = true, Domain = slots.ZeroOrPositive };
        leaf.TypeParametersList.Add(second);
        var inherited = slots.Closed(root, middle.TypeParametersList[0]);
        var nearer = slots.Closed(middle, second);
        var direct = slots.Closed(root, first);
        middle.BaseAbstractTypes.Add(inherited);
        leaf.BaseAbstractTypes.Add(nearer);
        leaf.BaseAbstractTypes.Add(direct);
        var receiver = new LocalVariable("m", slots.Closed(leaf, UnknownType.Instance, UnknownType.Instance));
        IReadOnlyList<ConstructedType> path = viaMiddle ? [nearer, inherited] : [direct];
        var guarded = viaMiddle == guardSelected ? second : first;
        var result = Result(receiver, root, "method", path);
        var a = new LocalVariable("a", result.Type);
        Statement[] body = site == "result"
            ? [HandBuiltSlots.Declare(a, result), Guard(receiver, Pair(a, "method"), guarded)]
            : [Guard(receiver, Take(receiver, root, path), guarded)];

        var found = Analyze(body);

        if(guardSelected)
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.Equal("MIST0626", Assert.Single(found).Number.Value);
        }
    }

    private (LocalVariable Receiver, MemberType Declaring) Receiver(bool viaAbstract, bool inherited, IMistType? closedSlot = null)
    {
        var declaring = HandBuiltSlots.Generic(viaAbstract
            ? new AbstractType("IMake<>", "Probe", new Scope(null), null, null)
            : HandBuiltModel.Class("Maker<>"), "N", slots.ZeroOrPositive);
        var receiver = declaring;
        if(inherited)
        {
            receiver = HandBuiltSlots.Generic(new AbstractType("IMore<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive);
            receiver.BaseAbstractTypes.Add(slots.Closed(declaring, receiver.TypeParametersList[0]));
        }

        return (new LocalVariable("m", slots.Closed(receiver, closedSlot ?? UnknownType.Instance)), declaring);
    }

    private MemberType? Holding(string shape)
    {
        return shape switch
        {
            "closing" => ring,
            "abstract closing" => box,
            _ => null,
        };
    }

    private ConstructedType Typed(MemberType? holding, IMistType slot)
    {
        return holding is null ? slots.ArrayOf(slot) : slots.Closed(holding, slot);
    }

    private ExpressionStatement Take(LocalVariable receiver, MemberType declaring, IReadOnlyList<ConstructedType> path)
    {
        var node = HandBuiltModel.Node();
        var noValue = slots.Refinements.Built.Type("Void");
        var method = new Method("Take", noValue, [new Parameter("a", slots.ArrayOf(declaring.TypeParametersList[0]))], new MemberModifiers()) { DeclaringType = declaring };
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = path };
        var access = new MemberAccessExpression(node, HandBuiltRefinements.Read(receiver), method.Name, noValue, member: new MethodGroupResult([method], paths));
        var call = new InvocationExpression(node, access, [slots.Create(slots.Capture(n))], noValue, method, [slots.ArrayOf(new UnknownValueType(slots.Int))]);
        return HandBuiltRefinements.Evaluate(call);
    }

    private Expression Result(LocalVariable receiver, MemberType declaring, string shape, IReadOnlyList<ConstructedType>? path = null, IMistType? closedSlot = null)
    {
        return Result(HandBuiltRefinements.Read(receiver), declaring, shape, path, closedSlot);
    }

    private Expression Result(Expression instance, MemberType declaring, string shape, IReadOnlyList<ConstructedType>? path = null, IMistType? closedSlot = null)
    {
        var slot = declaring.TypeParametersList[0];
        var (open, closed) = (Typed(Holding(shape), slot), Typed(Holding(shape), closedSlot ?? new UnknownValueType(slots.Int)));
        var node = HandBuiltModel.Node();
        if(shape == "property")
        {
            var property = new Property("Items", open, new MemberModifiers()) { DeclaringType = declaring };
            return new MemberAccessExpression(node, instance, property.Name, closed, member: new PropertyResult(property, declaring, []));
        }

        var method = new Method("Make", open, [], new MemberModifiers()) { DeclaringType = declaring };
        if(shape == "generic method")
        {
            method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method });
        }

        var paths = path is null ? null : new MethodGroupResult([method], new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = path });
        var access = new MemberAccessExpression(node, instance, method.Name, closed, shape == "generic method" ? [slots.Int] : [], member: paths);
        return new InvocationExpression(node, access, [], closed, method, []);
    }

    private Statement Guard(LocalVariable receiver, Statement consequence, TypeParameter? guarded = null)
    {
        var read = SlotOf(receiver, guarded);
        return HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, read), consequence);
    }

    private MemberAccessExpression SlotOf(LocalVariable receiver, TypeParameter? parameter = null)
    {
        return SlotOf(HandBuiltRefinements.Read(receiver), parameter);
    }

    private MemberAccessExpression SlotOf(Expression receiver, TypeParameter? parameter)
    {
        var slot = parameter ?? ((MemberType)((ConstructedType)receiver.Type).Definition).TypeParametersList[0];
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slots.Int, member: new TypeResult(slot));
    }

    private static MemberAccessExpression ReadField(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private SlotCapture CaptureSlot(LocalVariable receiver)
    {
        var read = SlotOf(receiver);
        return new SlotCapture($"{receiver.Name}.{read.MemberName}", slots.ZeroOrPositive, slots.Int, read, 1);
    }

    private ExpressionStatement Pair(LocalVariable first, string shape)
    {
        var node = HandBuiltModel.Node();
        var reference = HandBuiltRefinements.Read(first);
        var holding = Holding(shape);
        var paired = shape == "closing" ? ring : null;
        var (definition, ordinal) = holding is null ? (slots.Array, 1) : (holding, 0);
        var slot = definition.TypeParametersList[ordinal];
        var read = new MemberAccessExpression(node, reference, slot.Name, slots.Int, member: new TypeResult(slot));
        var inferred = new SlotCapture($"a.{slot.Name}", slots.ZeroOrPositive, slots.Int, read, 1);
        var size = slots.Capture(n);
        var next = shape == "closing"
            ? (Expression)new NewExpression(node, slots.Closed(ring, size.Value), [], null, [], null) { Captures = [size] }
            : slots.Create(size);
        var parameter = slots.Dependent("K");
        var noValue = slots.Refinements.Built.Type("Void");
        var pair = new Method("Pair", noValue, [new Parameter("x", Typed(holding, parameter)), new Parameter("y", Typed(paired, parameter))], new MemberModifiers { IsStatic = true });
        parameter.DeclaringMethod = pair;
        pair.TypeParametersList.Add(parameter);
        var callee = new MethodReferenceExpression(node, pair, [inferred.Value]);
        return HandBuiltRefinements.Evaluate(new InvocationExpression(node, callee, [reference, next], noValue, pair, [Typed(holding, inferred.Value), Typed(paired, inferred.Value)]) { Captures = [inferred] });
    }

    private static Statement Write(LocalVariable target, LocalVariable value)
    {
        return Store(target, HandBuiltRefinements.Read(value));
    }

    private static Statement Store(LocalVariable target, Expression value)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(target), value));
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}