using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class BodyLifetimeTests
{
    private readonly LifetimeFragments f = new();

    private static LifetimePlan Plan(params LocalDeclarationStatement[] locals)
    {
        return new LifetimePlan(new FlowGraphs(), locals.ToDictionary(item => item.Local));
    }

    private BodyLifetimes Read(Method method, LifetimePlan plan, TypeSubstitution? closing = null,
        LoanSources? sources = null, ConcreteType? storage = null)
    {
        closing ??= TypeSubstitution.Empty;
        return new BodyLifetimes(new FlowGraphs(), method, method.Body!, closing, plan, new([]), null, sources,
            type => type == f.Token || type == f.Shared || type == f.Task || type == f.ValueTask, type => type == f.Holder,
            new FlowContent(CloneDerivation.Empty, closing), storage);
    }

    [Fact]
    public void IncomingTasksStayWithTheCallerButValueTasksAndReplacementsEndHere()
    {
        var incoming = new Parameter("incoming", f.Task);
        var replaced = new Parameter("replaced", f.Task);
        var linear = new Parameter("linear", f.ValueTask);
        var start = new Method("Start", f.Task, [], new MemberModifiers { IsStatic = true });
        var body = Block(Run(new AssignmentExpression(Node(), Ref(replaced), f.Call(start), f.Task)));
        var method = f.Function("Work", body, incoming, replaced, linear);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, method);
        var lifetimes = Read(method, plan);

        Assert.Equal([new EntryHold(incoming, LifetimeRelease.None, Holding.Unowned),
            new EntryHold(replaced, LifetimeRelease.Guarded, Holding.Unowned),
            new EntryHold(linear, LifetimeRelease.AtExit, Holding.Owned)], lifetimes.Entry());
    }

    [Fact]
    public void ProjectedParameterHandsOnARelevantClosingWithoutAnotherExitRelease()
    {
        var slot = new TypeParameter("T", 0, new(null), null) { ProjectedOwnership = OwnershipKind.Unrestricted };
        var input = new Parameter("value", slot);
        var method = f.Function("StoreAt", Block(), input);
        var lifetimes = Read(method, Plan(), TypeSubstitution.Empty.With(slot, f.Shared));

        Assert.Equal(LifetimeRelease.None, lifetimes.Of(input));
    }

    [Fact]
    public void OnlyTheOwningScopeReceivesTheMatchedBindingsRelease()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var target = f.Local("target", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(Node(), f.Token, target) { MovesScrutinee = true };
        var held = Ref(source);
        var test = new IsPatternExpression(Node(), held, pattern, f.Boolean);
        var branch = new IfStatement(test, Block(), null);
        var plan = Plan();
        plan.Bind(new PatternHandoff(new MovingPatternSite(pattern, target, held, test, branch), source, Temporary: false));
        plan.Owe(target);
        var answers = Read(f.Function("Match", Block(branch)), plan);

        var move = Assert.Single(answers.Bindings(branch));
        Assert.Equal(answers.Binding(pattern), move);
        Assert.Same(source, move.Source);
        Assert.Same(target, move.Binding);
        Assert.Equal(LifetimeRelease.Guarded, move.Release);
        Assert.Empty(answers.Bindings(test));
    }

    [Fact]
    public void ClosingOnePlanFiltersTheParameterLocalHeldOperandDiscardAndReplacementTogether()
    {
        var open = f.Open();
        open.ConstraintsList.Clear();
        open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        var input = Owned("input", open);
        var local = Declare(f.Local("item", open), Ref(input));
        var value = Ref(local.Local);
        var write = Assign(local.Local, value);
        var discarded = Ref(local.Local);
        var method = f.Function("Use", Block(local, Run(write), Run(discarded)), input);
        var plan = Plan(local);
        plan.Cover(input);
        plan.Owe(input);
        plan.Cover(value);
        plan.HoldOperand(value);
        plan.Owe(value);
        plan.EndAtStatement(discarded);
        plan.Replace(write, local.Local, Holding.Owned);
        var linear = Read(method, plan, TypeSubstitution.Empty.With(open, f.Token));
        var affine = Read(method, plan, TypeSubstitution.Empty.With(open, f.Once));

        Assert.Equal(LifetimeRelease.None, affine.Of(input));
        Assert.Equal(LifetimeRelease.None, affine.Local(local).Release);
        Assert.Equal(LifetimeRelease.None, affine.OfHeld(value));
        Assert.False(affine.EndsAtStatement(discarded));
        Assert.Null(affine.Replacement(write));
        Assert.Equal(LifetimeRelease.AtExit, linear.Of(input));
        Assert.Equal(LifetimeRelease.AtExit, linear.Local(local).Release);
        Assert.Equal(LifetimeRelease.AtExit, linear.OfHeld(value));
        Assert.True(linear.EndsAtStatement(discarded));
        Assert.Same(local.Local, linear.Replacement(write)?.Owner);
    }

    [Fact]
    public void EntryHoldsTheReceiverBeforeTheParametersAndKeepsTheirOwnershipState()
    {
        var first = Owned("first", f.Token);
        var last = Owned("last", f.Token);
        var receiver = new object();
        var method = new Method("End", f.Void, [first, last], default) { Body = Block(), DeclaringType = f.Token };
        var plan = Plan();
        plan.Enter(last, Holding.Unowned);
        plan.Cover(first);
        plan.Owe(first);
        plan.Cover(receiver);
        plan.Owe(receiver);
        var reading = new BodyLifetimes(new FlowGraphs(), method, method.Body, TypeSubstitution.Empty, plan, new([]), receiver, null,
            null, null, new FlowContent(CloneDerivation.Empty, TypeSubstitution.Empty));

        Assert.Equal([new EntryHold(receiver, LifetimeRelease.AtExit, Holding.Owned),
            new EntryHold(first, LifetimeRelease.AtExit, Holding.Owned),
            new EntryHold(last, LifetimeRelease.None, Holding.Unowned)], reading.Entry());
    }

    [Fact]
    public void FollowedRelevantParametersEndOnlyOnPathsThatRetainThem()
    {
        var alias = Owned("alias", f.Shared, OwnershipKind.Borrowed);
        var frozen = Owned("frozen", f.Token, OwnershipKind.Frozen);
        var input = new Parameter("input", f.Shared);
        var moved = new Parameter("moved", f.Shared);
        var method = f.Function("Observe", Block(), alias, frozen, input, moved);
        var plan = Plan();
        plan.Follow(moved);
        plan.Follow(input);
        plan.Mark(Ref(input), input, false);
        plan.Owe(input);

        var reading = Read(method, plan);
        Assert.Equal([input, moved], reading.Entry().Select(hold => hold.Owner));
        Assert.Equal(LifetimeRelease.None, reading.Of(alias));
        Assert.Equal(LifetimeRelease.None, reading.Of(moved));
        Assert.Equal(LifetimeRelease.Guarded, reading.Of(input));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheUnreadTaskEndsAtExit(bool used)
    {
        var pending = Declare(f.Local("pending", f.Task), null);
        var plan = Plan(pending);
        plan.HoldTask(pending.Local, used ? HeldTask.Read : HeldTask.Unread);

        var hold = Read(f.Function("Wait", Block(pending)), plan).Local(pending);
        Assert.Equal(used ? LifetimeRelease.None : LifetimeRelease.AtExit, hold.Release);
        Assert.False(hold.Acquired);
    }

    [Theory]
    [InlineData(nameof(HeldTask.Watched))]
    [InlineData(nameof(HeldTask.HandedOn))]
    public void AUsedTaskNeedsNoGuardBeforeItsInitializerEvenWithAnEvaluationLoan(string usage)
    {
        var receiver = f.New(1);
        var pending = Declare(f.Local("pending", f.Task), Fresh(f.Task));
        var plan = Plan(pending);
        plan.HoldTask(pending.Local, System.Enum.Parse<HeldTask>(usage));
        var sources = new LoanSources(_ => [], _ => [receiver], _ => [], _ => []);
        var reading = Read(f.Function("Wait", Block(pending)), plan, sources: sources);

        Assert.Equal([receiver], reading.Loans.At(pending.Initializer!).Evaluation);
        var hold = reading.Local(pending);
        Assert.Equal(LifetimeRelease.None, hold.Release);
        Assert.False(hold.BeforeInitializer);
    }

    [Fact]
    public void OnlyTheInitializerReceiverEndsBeforeTheInitializedLocal()
    {
        var receiver = f.New(1);
        var argument = f.New(2);
        var initial = f.Call(f.Make);
        var local = Declare(f.Local("result"), initial);
        var plan = Plan(local);
        plan.Owe(local.Local);
        var sources = new LoanSources(_ => [], _ => [receiver, argument], _ => [argument, receiver], _ => [receiver]);
        var reading = Read(f.Function("Make", Block(local)), plan, sources: sources);

        Assert.Equal(new LocalHold(LifetimeRelease.Guarded, true, false), reading.Local(local));
        Assert.Equal([argument], reading.Loans.At(initial).Scope);
        Assert.Equal([receiver], reading.Loans.At(initial).Evaluation);
        Assert.True(reading.Loans.Lends(argument));
        Assert.True(reading.Loans.Lends(receiver));
        Assert.False(reading.Loans.Lends(initial));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATemporaryResultLivesThroughTheBindingOfItsBorrowedPayload(bool binds)
    {
        var definition = new ClassType("Result<,>", "Standard", null, null, null) { Modifiers = f.Token.Modifiers };
        var result = new ConstructedType(definition, [f.Token, f.Boolean]);
        var carrier = Literal(result);
        var property = new Property("Value", f.Token, default);
        var value = new MemberAccessExpression(Node(), carrier, "Value", f.Token, member: new PropertyResult(property, result, []));
        var pattern = new TypeTestPattern(Node(), f.Token, binds ? f.Local("held", f.Token, OwnershipKind.Borrowed) : null);
        var test = new IsPatternExpression(Node(), value, pattern, f.Boolean);
        var branch = new IfStatement(test, Block(), null);
        var sources = new LoanSources(_ => [], _ => [carrier], _ => [], _ => []);
        var loans = Read(f.Function("Use", Block(branch)), LifetimePlan.Empty, sources: sources).Loans.At(test);

        Assert.Same(carrier, Assert.Single(binds ? loans.Scope : loans.Evaluation));
        Assert.Empty(binds ? loans.Evaluation : loans.Scope);
    }

    [Fact]
    public void ARepeatedReceiverEndsOnEachTestAndIterationButAnOrdinaryOneLastsToScopeExit()
    {
        var test = f.Condition();
        var iterate = f.Call(f.Risky);
        var once = f.Call(f.Risky);
        var loop = new ForStatement(null, test, iterate, Block());
        var sources = new LoanSources(root => [root == once ? f.New(1) : f.New(2)], _ => [], _ => [], _ => []);
        var loans = Read(f.Function("Loop", Block(Run(once), loop)), LifetimePlan.Empty, sources: sources).Loans;

        Assert.Empty(loans.At(once).Evaluation);
        Assert.True(loans.Lends(Assert.Single(loans.At(once).Scope)));
        Assert.Empty(loans.At(test).Scope);
        Assert.True(loans.Lends(Assert.Single(loans.At(test).Evaluation)));
        Assert.True(loans.Lends(Assert.Single(loans.At(iterate).Evaluation)));
    }

    [Fact]
    public void TheDeclaredDropUsesThePlanForCoveredSlotsAndStorageForTheRest()
    {
        var method = f.HolderDrop(Block());
        var plan = Plan();
        plan.Cover(f.First);
        var reading = Read(method, plan);

        _ = Assert.IsType<ValueEnding.Call>(reading.Ending(f.Holder));
        Assert.Same(f.Second, Assert.Single(reading.Storage).Slot.Member);
    }

    [Fact]
    public void SynthesizedDropsEndOnlyDroppableStorageInDeclarationOrder()
    {
        f.Holder.FieldsList.Add(new Field("other", f.Int32, OwnershipKind.Unrestricted, default));
        var reading = Read(f.Function("End", Block()), LifetimePlan.Empty, storage: f.Holder);

        _ = Assert.IsType<ValueEnding.Storage>(reading.Ending(f.Holder));
        Assert.Equal([f.First, f.Second], reading.Storage.Select(hold => hold.Slot.Member));
        Assert.All(reading.Storage, hold => Assert.Equal(LifetimeRelease.AtExit, hold.Release));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ConstructorFailureOwesOnlyStoredOrPreviouslyFilledFields(bool sibling, bool initialized)
    {
        if(initialized)
        {
            f.Second.Initializer = f.New(2);
        }

        var method = new Constructor("Holder", f.Holder, [], default)
        {
            DeclaringType = f.Holder,
            Body = Block(Run(Store(f.First, f.New(1)))),
            ChainKind = sibling ? ConstructorChainKind.This : ConstructorChainKind.None,
        };

        var reading = Read(method, LifetimePlan.Empty);
        Assert.Equal(sibling, reading.FieldHeldOnEntry(f.First));
        Assert.True(reading.Builds(f.First));
        Assert.Equal(sibling || initialized, reading.FieldHeldOnEntry(f.Second));
        Assert.Equal(sibling || initialized, reading.Builds(f.Second));
        Assert.All(reading.Storage, hold => Assert.Equal(LifetimeRelease.Guarded, hold.Release));
    }

    [Fact]
    public void AFieldStillOwedOnFailureIsDeliveredOnEarlyReturnAndFallthrough()
    {
        var risk = f.Call(f.Risky);
        var early = new ReturnStatement(null, null);
        var body = Block(Run(Store(f.First, f.New(1))), Run(risk), f.If(Block(early)));
        var method = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder, Body = body };
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, method, f.Holder, exits: new LifetimeExits());
        var reading = Read(method, plan);

        Assert.Equal(Holding.Owned, reading.AtExit(risk)[f.First]);
        Assert.Equal(Holding.Unowned, reading.AtExit(early)[f.First]);
        Assert.Equal(Holding.Unowned, reading.AtExit(body)[f.First]);
    }

    [Fact]
    public void FailureDuringReleaseStillInstallsTheIncomingValueAndAnEmptySlotEndsNothing()
    {
        var plan = Plan();
        var full = Store(f.First, f.New(1));
        var empty = Store(f.Second, f.New(2));
        plan.Replace(full, f.First, Holding.Owned);
        plan.Replace(empty, f.Second, Holding.Owned);
        plan.RecordConstruction(full, ConstructionFact.Constructed);
        plan.RecordConstruction(empty, ConstructionFact.Empty);
        var reading = Read(f.Function("Replace", Block(Run(full), Run(empty))), plan);

        Assert.Equal(new ReplacementDuty(f.First, ConstructionFact.Constructed, true, true), reading.Replacement(full));
        Assert.Null(reading.Replacement(empty));
    }
}