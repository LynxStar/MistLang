using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class ConstructionTests
{
    private readonly LifetimeFragments f = new();

    private BodyRequest Request(Method method, LifetimePlan plan)
    {
        return TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, plan, new([]), f.Boolean, f.Int32,
            droppable: type => ReferenceEquals(type, f.Token) || ReferenceEquals(type, f.Plain), unit: f.Void, synthesizes: type => ReferenceEquals(type, f.Holder));
    }

    private (List<LoweredStatement> Steps, IReadOnlyList<BodyFinding> Findings) Lower(Method method, LifetimePlan plan)
    {
        var request = Request(method, plan);
        var body = BodyLowering.Lower(request);
        return (body.Block.Statements, BodyCheck.Findings(request, body));
    }

    private static LifetimePlan Plan(params LocalDeclarationStatement[] declarations)
    {
        var plan = new LifetimePlan(new FlowGraphs(), declarations.ToDictionary(declaration => declaration.Local));
        foreach(var declaration in declarations)
        {
            plan.Owe(declaration.Local);
        }

        return plan;
    }

    [Fact]
    public void ANestedConstructorReferencesOnlyItsFullyClosedType()
    {
        var outer = Class("Host<>");
        var inner = new ClassType("Item<>", "Probe", null, outer, null);
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        inner.TypeParametersList.Add(new TypeParameter("U", 0, inner.Scope, inner));
        var closing = new ConstructedType(inner, [f.Int32], new ConstructedType(outer, [f.Boolean]));
        var method = new Constructor("Item", inner, [], default) { DeclaringType = inner, Body = Block(), DeclarationNode = Node() };
        var request = TestRequests.Create(method, method.Body, TypeSubstitution.ForReceiver(closing), LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32, receiver: closing);

        var body = BodyLowering.Lower(request);

        Assert.DoesNotContain(body.References.Types, type => type is ConstructedType { TypeArguments.Count: 0 });
        Assert.Contains(closing, body.References.Types);
    }

    private Constructor Building(Block body)
    {
        return new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder, Body = body, DeclarationNode = Node() };
    }

    private static Release EndOf(LoweredStatement held)
    {
        var cleanup = Assert.IsType<OnExit>(held).Cleanup;
        return Assert.IsType<Release>(Assert.Single(cleanup.Statements is [Branch guarded] ? guarded.Then.Statements : cleanup.Statements));
    }

    [Fact]
    public void AValueWithNoReleaseMemberIsEndedByOneMemberThatEndsItsStorageInDeclarationOrder()
    {
        var declaration = LifetimeFragments.Declare(f.Local("held", f.Holder), f.New(1, f.Holder));

        var (steps, findings) = Lower(f.Function("Hold", Block(declaration)), Plan(declaration));

        Assert.Empty(findings);
        var call = Assert.IsType<Call>(Assert.IsType<Evaluate>(Assert.Single(EndOf(steps[1]).Action.Statements)).Operation);
        Assert.True(call.Target.Declaration is MemberBody { Origin: var origin } && ReferenceEquals(origin, f.Holder));
        var (member, inside) = Lower(call.Target.Declaration, Plan());
        Assert.Empty(inside);
        var outer = Assert.IsType<OnExit>(Assert.Single(member));
        var first = EndOf(Assert.Single(outer.During.Statements));
        var second = EndOf(outer);
        Assert.Same(f.First, Assert.IsType<MemberPlace>(first.Target).Field);
        Assert.Same(f.Second, Assert.IsType<MemberPlace>(second.Target).Field);
        Assert.True(first.Action.Statements is [Declare { Initial: Read { Place: MemberPlace read } } taken, Release { Target: LocalPlace ended } inner]
            && ReferenceEquals(read.Field, f.First) && ended.Local == taken.Local
            && inner.Action.Statements is [Evaluate { Operation: Call { Target.Declaration.Name: "Drop" } }]);
    }

    [Fact]
    public void AStorageSlotThatHoldsNothingToEndIsLeftAlone()
    {
        f.Holder.FieldsList.Insert(1, new Field("Count", f.Int32, default, default) { DeclaringType = f.Holder });

        var (member, findings) = Lower(MemberBody.Routine(f.Holder, f.Void).Declaration, Plan());

        Assert.Empty(findings);
        var outer = Assert.IsType<OnExit>(Assert.Single(member));
        Assert.Same(f.Second, Assert.IsType<MemberPlace>(EndOf(outer).Target).Field);
        Assert.Same(f.First, Assert.IsType<MemberPlace>(EndOf(Assert.Single(outer.During.Statements)).Target).Field);
    }

    [Fact]
    public void ASlotWhoseTypeOwesNothingOfItsOwnIsEndedBecauseTheRequestSaysItsStorageEndsIt()
    {
        var kept = new Field("Kept", f.Plain, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Insert(1, kept);

        var (member, findings) = Lower(MemberBody.Routine(f.Holder, f.Void).Declaration, Plan());

        Assert.Empty(findings);
        var middle = Assert.IsType<OnExit>(Assert.Single(Assert.IsType<OnExit>(Assert.Single(member)).During.Statements));
        var ended = EndOf(middle);
        Assert.Same(kept, Assert.IsType<MemberPlace>(ended.Target).Field);
        Assert.True(ended.Action.Statements is [Declare { Initial: Read } read, Release { Target: LocalPlace value }] && value.Local == read.Local);
    }

    private Constructor Chaining(Parameter[] own, Parameter[] taken, params Expression[] arguments)
    {
        var chain = new Constructor("Box", f.Box, [.. own], default)
        {
            DeclaringType = f.Box,
            DeclarationNode = Node(),
            ChainedConstructor = new Constructor("Box", f.Box, [.. taken], default) { DeclaringType = f.Box },
            ChainKind = ConstructorChainKind.This,
            ChainParameterTypes = [.. taken.Select(parameter => parameter.Type)],
            Body = Block(LifetimeFragments.Run(f.Call(f.Risky))),
        };
        chain.ChainArgumentsList.AddRange(arguments);
        return chain;
    }

    [Fact]
    public void AParameterAConstructorKeepsIsHeldAcrossItsDelegation()
    {
        var kept = LifetimeFragments.Owned("kept", f.Token);
        var plan = Plan();
        plan.Cover(kept);
        plan.Owe(kept);

        var (steps, findings) = Lower(Chaining([kept], [new Parameter("x", f.Int32)], Literal(f.Int32, 0)), plan);

        Assert.Empty(findings);
        var held = Assert.IsType<OnExit>(Assert.Single(steps));
        Assert.True(held.During.Statements is [DelegateConstruction, Evaluate]);
        Assert.Same(kept, Assert.IsType<Release>(Assert.Single(held.Cleanup.Statements)).Origin);
    }

    [Fact]
    public void AChainThatHandsAParameterOnAndComputesAnArgumentIsRefusedByName()
    {
        var passed = LifetimeFragments.Owned("passed", f.Token);
        var chain = Chaining([passed], [LifetimeFragments.Owned("t", f.Token), new Parameter("n", f.Int32)], LifetimeFragments.Ref(passed), f.Call(f.Risky));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => BodyLowering.Lower(Request(chain, Plan())));

        Assert.Equal("release: a parameter handed on by a constructor chain that also computes an argument", refusal.Message);
    }

    private (List<LoweredStatement> Steps, IReadOnlyList<BodyFinding> Findings, LoweredLocal Held) Assigned(ConstructionFact? before, bool startsHeld)
    {
        var coin = f.Coin();
        var mint = new Method("Mint", coin, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var declaration = LifetimeFragments.Declare(f.Local("held", coin), startsHeld ? f.Call(mint) : null);
        var assignment = LifetimeFragments.Assign(declaration.Local, f.Call(mint));
        var plan = Plan(declaration);
        plan.Cover(declaration.Local);
        if(!startsHeld)
        {
            plan.Mark(assignment, declaration.Local, true);
        }

        if(before != ConstructionFact.Empty)
        {
            plan.Replace(assignment, declaration.Local, Holding.Owned);
        }

        if(before is { } recorded)
        {
            plan.RecordConstruction(assignment, recorded);
        }

        var (steps, findings) = Lower(f.Function("Probe", Block(declaration, LifetimeFragments.Run(assignment))), plan);
        return (steps, findings, Assert.IsType<Declare>(steps[0]).Local);
    }

    [Fact]
    public void AnAssignmentToAnEmptyPlaceStoresAndEndsNothing()
    {
        var (steps, findings, held) = Assigned(ConstructionFact.Empty, startsHeld: false);

        Assert.Empty(findings);
        var flag = Assert.IsType<Declare>(steps[1]).Local;
        var during = Assert.IsType<OnExit>(steps[2]).During.Statements;
        Assert.True(during is [Declare { Initial: Call } made, Store { Target: LocalPlace target, Value: LocalValue value }, .., Store { Target: LocalPlace raised, Value: Constant { Value: true } }]
            && target.Local == held && value.Local == made.Local && raised.Local == flag);
        Assert.DoesNotContain(during, step => step is OnExit or Release or Branch or Declare { Initial: Read });
    }

    [Fact]
    public void AnAssignmentToAConstructedPlaceEndsTheOldValueWithoutAskingAnyFlag()
    {
        var (steps, findings, held) = Assigned(ConstructionFact.Constructed, startsHeld: true);

        Assert.Empty(findings);
        var during = Assert.IsType<OnExit>(steps[1]).During.Statements;
        var replaced = Assert.IsType<OnExit>(during[2]);
        Assert.True(replaced.During.Statements is [Declare { Initial: Read { Place: LocalPlace read } } old, Release { Target: LocalPlace ended }]
            && read.Local == held && ended.Local == old.Local);
        Assert.True(replaced.Cleanup.Statements is [Store { Target: LocalPlace target }] && target.Local == held);
    }

    [Fact]
    public void AnAssignmentWhoseStateDependsOnThePathTestsTheFlagBeforeItReadsTheOldValue()
    {
        var (steps, findings, held) = Assigned(null, startsHeld: false);

        Assert.Empty(findings);
        var flag = Assert.IsType<Declare>(steps[1]);
        Assert.True(flag is { Local.Kind: LoweredLocalKind.OwnershipFlag, Initial: Copy { Value: Constant { Value: false } } });
        var replaced = Assert.IsType<OnExit>(Assert.IsType<OnExit>(steps[2]).During.Statements[2]);
        var guarded = Assert.IsType<Branch>(Assert.Single(replaced.During.Statements));
        Assert.Same(flag.Local, Assert.IsType<LocalValue>(guarded.Condition).Local);
        Assert.True(guarded.Then.Statements is [Declare { Initial: Read { Place: LocalPlace read } } old, Release { Target: LocalPlace ended }]
            && read.Local == held && ended.Local == old.Local);
        Assert.True(replaced.Cleanup.Statements is [Store { Target: LocalPlace target }, Store { Target: LocalPlace raised, Value: Constant { Value: true } }]
            && target.Local == held && raised.Local == flag.Local);
    }

    [Fact]
    public void AStateKeptBesideAStaticFieldIsRefusedByName()
    {
        var coin = f.Coin();
        var spare = new Field("Spare", coin, default, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var assignment = LifetimeFragments.Store(spare, LifetimeFragments.Made(coin));
        var plan = Plan();
        plan.Replace(assignment, null, Holding.Owned);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Lower(f.Function("Fill", Block(LifetimeFragments.Run(assignment))), plan));

        Assert.Contains("known only at run time", refusal.Message, StringComparison.Ordinal);
    }

    private (BodyRequest Request, LoweredBody Body) LeavingEarly()
    {
        var early = new ReturnStatement(null, null);
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, true)),
            LifetimeFragments.Run(LifetimeFragments.Store(f.First, f.New(1))), f.If(Block(early)),
            LifetimeFragments.Run(LifetimeFragments.Store(f.Second, f.New(2))));
        var request = Request(Building(body), Plan());
        return (request, BodyLowering.Lower(request));
    }

    [Fact]
    public void AConstructorEndsTheSlotsItFilledWhenAStepFailsAndHandsThemOverWhereItReturns()
    {
        var (request, body) = LeavingEarly();
        var steps = body.Block.Statements;

        Assert.Empty(BodyCheck.Findings(request, body));
        var second = Assert.IsType<Declare>(steps[0]);
        var outer = Assert.IsType<OnExit>(steps[1]);
        var first = Assert.IsType<Declare>(outer.During.Statements[0]);
        var inner = Assert.IsType<OnExit>(outer.During.Statements[1]);
        Assert.True(first.Initial is Copy { Value: Constant { Value: false } } && second.Initial is Copy { Value: Constant { Value: false } });
        Assert.Same(f.First, first.Local.Origin);
        Assert.Same(f.Second, second.Local.Origin);
        Assert.True(inner.Cleanup.Statements is [Branch { Condition: LocalValue asked, Then.Statements: [Release { Target: MemberPlace ended }] }]
            && asked.Local == first.Local && ReferenceEquals(ended.Field, f.First));
        Assert.True(outer.Cleanup.Statements is [Branch { Condition: LocalValue later, Then.Statements: [Release { Target: MemberPlace last }] }]
            && later.Local == second.Local && ReferenceEquals(last.Field, f.Second));

        var built = inner.During.Statements;
        Assert.True(built[1] is Declare { Initial: Construct } && built[2] is Store { Target: MemberPlace filled } && ReferenceEquals(filled.Field, f.First)
            && built[3] is Store { Target: LocalPlace raised, Value: Constant { Value: true } } && raised.Local == first.Local);
        var leaving = Assert.IsType<Branch>(built[4]).Then.Statements;
        Assert.True(leaving is [Store { Value: Constant { Value: false } } one, Store { Value: Constant { Value: false } } other, Return]
            && new HashSet<LoweredLocal?> { one.Target.Root, other.Target.Root }.SetEquals([first.Local, second.Local]));
        Assert.True(built[^2] is Store { Value: Constant { Value: false } } && built[^1] is Store { Value: Constant { Value: false } });
    }

    [Fact]
    public void TheCheckReportsAConstructorThatReleasesASlotItReturns()
    {
        var (request, body) = LeavingEarly();
        var inner = Assert.IsType<OnExit>(Assert.IsType<OnExit>(body.Block.Statements[1]).During.Statements[1]);
        Assert.IsType<Branch>(inner.During.Statements[4]).Then.Statements.RemoveRange(0, 2);

        var findings = BodyCheck.Findings(request, body);

        Assert.Contains(findings, finding => finding.Rule == BodyRule.ReleasedExactlyOnce
            && finding.Detail.Contains("is released though the constructor returns", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCheckReportsASlotFilledWithoutItsFlagRaised()
    {
        var (request, body) = LeavingEarly();
        var inner = Assert.IsType<OnExit>(Assert.IsType<OnExit>(body.Block.Statements[1]).During.Statements[1]);
        inner.During.Statements.RemoveAt(3);

        var findings = BodyCheck.Findings(request, body);

        Assert.Contains(findings, finding => finding.Rule == BodyRule.ReleasedExactlyOnce
            && finding.Detail.Contains("the field First is not released when a step throws", StringComparison.Ordinal));
    }
}