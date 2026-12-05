using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BodyCheckFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class BodyCheckInferenceTests
{
    private readonly BodyCheckFragments f = new();
    private readonly LocalVariable a;
    private readonly LocalVariable y;

    public BodyCheckInferenceTests()
    {
        a = f.Name("a", "owned");
        y = f.Name("y");
    }

    [Fact]
    public void ALocalDeclaredFromAConstructionIsOwnedAndARefusalThroughItIsReportedAsItStands()
    {
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(y, new Place("new Gauge(1)")),
            Use("Sink(y)", new Place(y), UseAction.Move),
            Use("Look(y)", new Place(y), UseAction.Freeze)));

        Assert.Equal(Holder.Owner, findings.Annotation.Tiers[y]);
        Assert.Equal(["Look(y)"], Refused(findings));
        Assert.Empty(findings.Untiered);
        Assert.Equal(1, f.Passes);
    }

    [Theory]
    [InlineData("owned", false, "Owner")]
    [InlineData("owned", true, "Borrowed")]
    [InlineData("frozen", true, "Frozen")]
    [InlineData("readonly ref", false, "ReadonlyRef")]
    public void ALocalStartsAtTheFirstTierItsSourceCanGrant(string holder, bool field, string expected)
    {
        var source = new Place(f.Name("s", holder));
        var findings = f.Check(f.Body(Holder.Borrowed, Declare(y, field ? source.Field(f.U.Inner) : source)));

        Assert.Equal(Enum.Parse<Holder>(expected), findings.Annotation.Tiers[y]);
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void ALocalDeclaredFromOneOfSeveralPlacesTakesATierThatEachOfThemCanGrant()
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Declare(y, new Place(a), new Place(f.Name("lease", "frozen")))));

        Assert.Equal(Holder.Frozen, findings.Annotation.Tiers[y]);
    }

    [Fact]
    public void ARefusalWhoseReasonTheDeclarationMadeLowersTheLocalOneTierAtATimeUntilNoneIsChargedToIt()
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Declare(y, new Place(a)), Use("Look(a)", new Place(a), UseAction.Freeze)));

        Assert.Equal(Holder.Frozen, findings.Annotation.Tiers[y]);
        Assert.Empty(findings.Uses);
        Assert.Equal(3, f.Passes);
    }

    [Fact]
    public void ARefusedUseMadeThroughALocalIsChargedToItAndAtReadonlyRefTheLocalHasNoTier()
    {
        var lease = f.Name("lease", "frozen");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(y, new Place(lease)),
            Use("Tune(y)", new Place(y), UseAction.Borrow),
            Use("y.V = 1", new Place(y).Field(f.U.V), UseAction.Write)));

        var untiered = Assert.Single(findings.Untiered);

        Assert.Equal((y, "Tune(y)", Holder.ReadonlyRef), (untiered.Local, untiered.Refused.Use.At, untiered.Refused.Holder));
        Assert.Equal(Holder.ReadonlyRef, findings.Annotation.Tiers[y]);
        Assert.Equal(["Tune(y)", "y.V = 1"], Refused(findings));
        Assert.Equal(3, f.Passes);
    }

    [Fact]
    public void ARefusalChargedToNoLocalIsReportedAsItStandsAndLowersNothing()
    {
        var b = f.Name("b", "owned");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(y, new Place(b)),
            Use("Sink(a)", new Place(a), UseAction.Move),
            Use("Look(a)", new Place(a), UseAction.Freeze)));

        Assert.Equal(Holder.Owner, findings.Annotation.Tiers[y]);
        Assert.Equal(["Look(a)"], Refused(findings));
        Assert.Equal(1, f.Passes);
    }

    [Fact]
    public void TwoLocalsAreSolvedTogetherAndLoweringOneLowersTheLocalDeclaredFromIt()
    {
        var x = f.Name("x");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(x, new Place(a)),
            Declare(y, new Place(x)),
            Use("Look(a)", new Place(a), UseAction.Freeze)));

        Assert.Equal((Holder.Frozen, Holder.Frozen), (findings.Annotation.Tiers[x], findings.Annotation.Tiers[y]));
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void TheFirstChargedRefusalInSourceOrderIsLoweredFirstAndEachRunLowersOneLocal()
    {
        var b = f.Name("b", "owned");
        var z = f.Name("z");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(y, new Place(a)),
            Declare(z, new Place(b)),
            Use("Look(b)", new Place(b), UseAction.Borrow),
            Use("Look(a)", new Place(a), UseAction.Freeze)));

        Assert.Equal((Holder.Frozen, Holder.ReadonlyRef), (findings.Annotation.Tiers[y], findings.Annotation.Tiers[z]));
        Assert.Equal(["Look(b)"], Refused(findings));
        Assert.Equal(z, Assert.Single(findings.Untiered).Local);
        Assert.Equal(6, f.Passes);
    }

    [Fact]
    public void RefusalsAreReportedAndChargedInSourceOrderWhateverOrderTheGraphHoldsTheirSteps()
    {
        var z = f.Name("z");
        var first = NestedFragments.Run(HandBuiltModel.Literal(f.U.F.Int32, 1L));
        var second = NestedFragments.Run(HandBuiltModel.Literal(f.U.F.Int32, 2L));
        var root = f.Root(
            HandBuiltModel.Block(first, second),
            Declare(z, new Place(f.Name("lease", "frozen"))),
            Does("Tune(z)", view => [Call.Of(new Use(new Place(z), view.HolderOf(new Place(z)), UseAction.Borrow, second))]),
            Does("z.V = 1", view => [Call.Of(new Use(new Place(z).Field(f.U.V), view.HolderOf(new Place(z)), UseAction.Write, first))]));

        var findings = f.Check(new CheckedBody("member", [root], Holder.Borrowed) { Body = root });

        Assert.Equal([first, second], findings.Uses.Select(found => found.Refusal.Use.At));
        Assert.Same(first, Assert.Single(findings.Untiered).Refused.Use.At);
    }

    [Fact]
    public void ARefusalBesideTheUseADeclarationMadeIsChargedToThatDeclarationsLocal()
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Does(
            "var y = Pair(a)",
            view =>
            {
                var lent = OwnershipTable.Lends(view.TierOf(y));

                return
                [
                    new Call
                    {
                        Uses = [new Use(new Place(a), Holder.Owner, lent ?? UseAction.Move, "y", lent is null ? null : y), new Use(new Place(a), Holder.Owner, UseAction.Freeze, "beside")],
                        Starts = [new Place(y)],
                    },
                ];
            },
            FlowStepKind.Declare)));

        Assert.Equal(Holder.Frozen, findings.Annotation.Tiers[y]);
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void ADeclarationARowRefusesUnderALeaseTierKeepsWhatItWasDeclaredFromSoInferenceEnds()
    {
        var e = f.Name("e");
        var findings = f.Check(f.Body(Holder.Borrowed, Does(
            "var e = Make().Inner",
            view => OwnershipTable.Lends(view.TierOf(e)) is null
                ? [new Call { Uses = [new Use(new Place("Make()").Field(f.U.Inner), Holder.Owner, UseAction.Move, "Make().Inner")], Starts = [new Place(e)] }]
                : [new Call { Starts = [new Place(e)], Refused = [new RowRefusal(RowReason.LeaseOfUnownedValue, "Make().Inner")] }],
            FlowStepKind.Declare)));

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[e]);
        Assert.Equal(RowReason.LeaseOfUnownedValue, Assert.Single(findings.Rows).Refusal.Reason);
        Assert.Equal(2, f.Passes);
    }

    [Fact]
    public void ANameDeclaredFromNoOtherPlaceOwnsItsValueAndIsNeverLowered()
    {
        var unassigned = f.Name("unassigned");
        var first = f.Name("first");
        var matched = f.Name("matched");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Does("Gauge unassigned;", _ => [new Call { Starts = [new Place(unassigned)] }], FlowStepKind.Declare),
            Does("var (first, _) = a", view => [Call.Of(new Use(new Place(a), view.HolderOf(new Place(a)), UseAction.Move, "tuple")), new Call { Starts = [new Place(first)] }], FlowStepKind.Introduce),
            Does("Make() is Gauge matched", _ => [new Call { Uses = [new Use(new Place("Make()"), Holder.Owner, UseAction.Move, "Make()")], Starts = [new Place(matched)] }], FlowStepKind.Bind),
            Use("Sink(first)", new Place(first), UseAction.Move),
            Use("Look(first)", new Place(first), UseAction.Freeze)));

        Assert.Equal((Holder.Owner, Holder.Owner, Holder.Owner), (findings.Annotation.Tiers[unassigned], findings.Annotation.Tiers[first], findings.Annotation.Tiers[matched]));
        Assert.Equal(["Look(first)"], Refused(findings));
        Assert.Equal(1, f.Passes);
    }

    [Theory]
    [InlineData("owned", "Borrowed")]
    [InlineData("frozen", "Frozen")]
    public void APatternNameHasTheTierItsScrutineeIsReachedThroughCappedAtBorrowed(string holder, string expected)
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Bind(y, new Place(f.Name("s", holder)))));

        Assert.Equal(Enum.Parse<Holder>(expected), findings.Annotation.Tiers[y]);
    }

    [Fact]
    public void APatternNameIsNotLoweredByTheRefusalItsGrantIsTheReasonFor()
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Bind(y, new Place(a)), Use("Look(a)", new Place(a), UseAction.Freeze)));

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[y]);
        Assert.Equal(y, Assert.Single(findings.Uses).Refusal.Lent?.Until);
        Assert.Equal(2, f.Passes);
    }

    [Fact]
    public void APatternNameFollowsTheLocalItIsBoundOverWhenThatLocalIsLowered()
    {
        var x = f.Name("x");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Declare(x, new Place(a)),
            Bind(y, new Place(x)),
            Use("Look(x)", new Place(x), UseAction.Freeze)));

        Assert.Equal((Holder.Frozen, Holder.Frozen), (findings.Annotation.Tiers[x], findings.Annotation.Tiers[y]));
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void AScopeThatTakesItsValueHoldsItAtBorrowed()
    {
        var findings = f.Check(f.Body(Holder.Borrowed, Install(y, takes: true, new Place(a)), Use("Sink(y)", new Place(y), UseAction.Move)));

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[y]);
        Assert.Equal(Holder.Borrowed, Assert.Single(findings.Uses).Refusal.Holder);
    }

    [Theory]
    [InlineData("borrowed", "Freeze", "Frozen", 0)]
    [InlineData("borrowed", "Borrow", "Borrowed", 0)]
    [InlineData("frozen", "Borrow", "Frozen", 1)]
    public void AScopeOverALeaseIsHeldFrozenAndRaisedOnceWhereAReadUnderItNeedsBorrowedAndTheSourceCanGrantIt(string source, string read, string expected, int refused)
    {
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Install(y, takes: false, new Place(f.Name("s", source))),
            Use("Read()", new Place(y), Enum.Parse<UseAction>(read), role: UseRole.Installed)));

        Assert.Equal(Enum.Parse<Holder>(expected), findings.Annotation.Tiers[y]);
        Assert.Equal(refused, findings.Uses.Length);
    }

    [Fact]
    public void ANameDeclaredFromAScopeFollowsTheScopeWhenItIsRaised()
    {
        var c = f.Name("c");
        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Install(c, takes: false, new Place(f.Name("p", "borrowed"))),
            Bind(y, new Place(c)),
            Use("y.V = 9", new Place(y).Field(f.U.V), UseAction.Write),
            Does("the end of y", _ => [new Call { Releases = [y] }], FlowStepKind.End),
            Use("Bump()", new Place(c), UseAction.Borrow, role: UseRole.Installed)));

        Assert.Equal((Holder.Borrowed, Holder.Borrowed), (findings.Annotation.Tiers[c], findings.Annotation.Tiers[y]));
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void AScopeThatNamesNoBindingIsRaisedThroughWhatContextHolds()
    {
        var scope = "with (lease)";
        var lease = f.Name("lease", "borrowed");

        Place held(BodyView view)
        {
            return new Place(view.Context.FirstOrDefault(known => ReferenceEquals(known.Scope, scope)) ?? new Installed(scope, Holder.Frozen));
        }

        var findings = f.Check(f.Body(
            Holder.Borrowed,
            Does(
                "install",
                view => [new Call { Uses = [new Use(new Place(lease), Holder.Borrowed, OwnershipTable.Lends(view.HolderOf(held(view))) ?? UseAction.Borrow, "lease", scope, UseRole.Installed)], Starts = [held(view)] }],
                FlowStepKind.Run),
            Does("Bump()", view => [Call.Of(new Use(held(view), view.HolderOf(held(view)), UseAction.Borrow, "Bump()", Role: UseRole.Installed))])));

        Assert.Empty(findings.Uses);
        Assert.Contains(new Installed(scope, Holder.Borrowed), f.Last!.Context);
    }

    [Fact]
    public void AnInheritedContextValueIsHeldAtTheTierTheMembersSignatureGivesAndSoIsItsClauseName()
    {
        var clause = new LocalVariable("conn", f.U.Gauge) { IsContextBound = true, IsClauseBound = true };
        var receiver = new LocalVariable("self", f.U.Gauge) { IsReceiver = true };
        var body = f.Body(Holder.Frozen, Does("nothing", _ => [])) with { Reads = [new ContextRead(f.U.Gauge, Holder.Borrowed)] };

        var findings = f.Check(body);

        Assert.Equal<Installed>([new Installed(f.U.Gauge, Holder.Borrowed)], f.Last!.Context);
        Assert.Equal((Holder.Borrowed, Holder.Frozen), (f.Last.TierOf(clause), f.Last.TierOf(receiver)));
        Assert.Equal((Holder.Owner, Holder.BorrowedRef), (f.Last.TierOf(f.Name("parameter")), f.Last.TierOf(f.Name("slot", "borrowed ref"))));
        Assert.Empty(findings.Proved.Reads);
    }
}