using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePatternDecisionTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;

    public UsesTablePatternDecisionTests()
    {
        u = p.U;
    }

    [Fact]
    public void AnOwnedElementBoundAfterTheFirstTuplePositionIsRefusedAtThatPosition()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Int32, u.F.Engine);
        var e = u.Local("e", u.F.Engine, Holder.Frozen);
        var named = Any(u.F.Engine, e);
        var tuple = Tuple(pair, null, false, Any(u.F.Int32, u.Local("k", u.F.Int32)), named);

        var bind = Assert.Single(u.At(named, p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple), FlowStepKind.Bind));

        Assert.Equal([RowReason.MemberBoundByPattern], bind.Refused.Select(refusal => refusal.Reason));
        Assert.Equal(new TupleElement(tuple, 1), bind.Refused[0].Subject);
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(e), Assert.Single(bind.Starts));
    }

    [Fact]
    public void ACopyableElementBoundAfterAnOwnedOneIsNeitherRefusedNorAGrant()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var named = Any(u.F.Int32, u.Local("k", u.F.Int32));
        var tuple = Tuple(pair, null, false, Any(u.F.Engine), named);

        var bind = Assert.Single(u.At(named, p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple), FlowStepKind.Bind));

        Assert.Empty(bind.Uses);
        Assert.Empty(bind.Refused);
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("a frozen lease")]
    [InlineData("a field of an owned value")]
    [InlineData("an optional")]
    [InlineData("an owned type parameter")]
    [InlineData("a temporary")]
    public void AnOwnedValueBoundUnderAnAbstractTypeIsRefusedAsSharedAndNothingIsTakenFromIt(string scrutinee)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var open = LendingConventionTests.Type("owned type parameter");
        var name = u.Local("p", contract);
        var pattern = Test(contract, name);
        (Expression Matched, IMistType Owned) found = scrutinee switch
        {
            "an owned local" => (UsesFragments.Ref(u.Local("e", u.F.Engine)), u.F.Engine),
            "a frozen lease" => (UsesFragments.Ref(u.Local("e", u.F.Engine, Holder.Frozen)), u.F.Engine),
            "a field of an owned value" => (OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Inner), u.F.Engine),
            "an optional" => (UsesFragments.Ref(u.Local("m", new UnionType([u.F.Engine, u.F.Model.Type("Void")]))), u.F.Engine),
            "an owned type parameter" => (UsesFragments.Ref(u.Local("x", open, Holder.Borrowed)), open),
            _ => (UsesFragments.Call(u.Static("Make", u.F.Engine), null), u.F.Engine),
        };

        var bind = Assert.Single(u.At(pattern, p.Is(found.Matched, pattern), FlowStepKind.Bind));
        var refusal = Assert.Single(bind.Refused);

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(pattern, refusal.At);
        Assert.Same(name, refusal.Subject);
        Assert.Same(found.Owned, refusal.ValueType);
        Assert.Same(contract, refusal.TargetType);
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(name), Assert.Single(bind.Starts));
    }

    [Fact]
    public void ASwitchArmThatBindsItsOwnedScrutineeUnderAnAbstractTypeIsRefusedAtThatArmsPattern()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var pattern = Test(contract, u.Local("p", contract));
        var choice = Switch(
            UsesFragments.Ref(u.Local("e", u.F.Engine)), u.F.Int32,
            Arm(pattern, HandBuiltModel.Literal(u.F.Int32, 1L)), Arm(Any(u.F.Engine), HandBuiltModel.Literal(u.F.Int32, 0L)));

        var refusal = Assert.Single(Assert.Single(u.At(pattern, choice, FlowStepKind.Bind)).Refused);

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(pattern, refusal.At);
    }

    [Fact]
    public void TheSharedRefusalOfAPatternNamesTheScrutineeTheOwnedTypeAndTheAbstractTypeAtThePattern()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var pattern = Test(contract, u.Local("p", contract));
        var named = p.Is(UsesFragments.Ref(u.Local("page", u.F.Engine)), pattern);
        var made = p.Is(UsesFragments.Call(u.Static("Make", u.F.Engine), null), pattern);

        var report = ReportFragments.Single(Assert.Single(Assert.Single(u.At(pattern, named, FlowStepKind.Bind)).Refused), u.View(named));
        var unnamed = ReportFragments.Single(Assert.Single(Assert.Single(u.At(pattern, made, FlowStepKind.Bind)).Refused), u.View(made));

        Assert.Equal("MIST0621", report.Descriptor.Number.Value);
        Assert.Same(pattern.Node, report.At);
        Assert.Equal(["'page'", "Engine", "IPoke"], ReportFragments.Args(report));
        Assert.Equal(["the matched value", "Engine", "IPoke"], ReportFragments.Args(unnamed));
    }

    [Fact]
    public void ANameThatIsNoSharedHolderOfAnOwnedValueIsNotRefused()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var engine = u.Local("e", u.F.Engine);
        var ordinary = Test(contract, u.Local("p", contract));
        var kept = Test(u.F.Engine, u.Local("n", u.F.Engine, Holder.Borrowed));
        var member = Test(u.Text, u.Local("s", u.Text));
        var moving = Test(contract, u.Local("m", contract), moves: true);

        var overOrdinary = u.At(ordinary, p.Is(UsesFragments.Ref(u.Local("q", contract)), ordinary), FlowStepKind.Bind);
        var lease = u.At(kept, p.Is(UsesFragments.Ref(engine), kept), FlowStepKind.Bind);
        var ofUnion = u.At(member, p.Is(UsesFragments.Ref(u.Local("x", new UnionType([u.F.Engine, u.Text]))), member), FlowStepKind.Bind);
        var writtenOwned = u.At(moving, p.Is(UsesFragments.Ref(engine), moving), FlowStepKind.Bind);

        Assert.Empty(UsesFragments.Refused(overOrdinary));
        Assert.Empty(UsesFragments.Refused(lease));
        Assert.Equal(["e:Borrow"], UsesFragments.Uses(lease));
        Assert.Empty(UsesFragments.Refused(ofUnion));
        Assert.Equal(["x:Read"], UsesFragments.Uses(ofUnion));
        Assert.Empty(UsesFragments.Refused(writtenOwned));
    }

    [Theory]
    [InlineData("a named arm", "a type test")]
    [InlineData("a temporary arm", "a type test")]
    [InlineData("a named arm", "a catch-all")]
    public void AnOwnedValueASwitchSelectsIsRefusedAsSharedUnderAnAbstractName(string arm, string bound)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var name = u.Local("p", contract);
        Pattern pattern = bound == "a type test" ? Test(contract, name) : Any(contract, name);
        Expression owned = arm == "a named arm" ? UsesFragments.Ref(u.Local("e", u.F.Engine)) : UsesFragments.Call(u.Static("Make", u.F.Engine), null);

        var bind = Assert.Single(u.At(pattern, p.Is(Mixed(contract, owned), pattern), FlowStepKind.Bind));
        var refusal = Assert.Single(bind.Refused);

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(pattern, refusal.At);
        Assert.Same(name, refusal.Subject);
        Assert.Same(u.F.Engine, refusal.ValueType);
        Assert.Same(contract, refusal.TargetType);
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(name), Assert.Single(bind.Starts));
    }

    [Fact]
    public void ANameThatKeepsTheOwnershipOrIsAnOrdinaryClassIsNotRefusedOverASwitchThatSelectsAnOwnedValue()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var plain = new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var kept = Test(u.F.Engine, u.Local("n", u.F.Engine, Holder.Borrowed));
        var ordinary = Test(plain, u.Local("z", plain));

        var lease = u.At(kept, p.Is(Mixed(contract, UsesFragments.Ref(u.Local("e", u.F.Engine))), kept), FlowStepKind.Bind);
        var other = u.At(ordinary, p.Is(Mixed(contract, UsesFragments.Ref(u.Local("e", u.F.Engine))), ordinary), FlowStepKind.Bind);

        Assert.Empty(UsesFragments.Refused(lease));
        Assert.Equal(["e:Borrow"], UsesFragments.Uses(lease));
        Assert.Empty(UsesFragments.Refused(other));
    }

    [Theory]
    [InlineData("a class declared in Mist", false)]
    [InlineData("a sealed class", false)]
    [InlineData("a struct", false)]
    [InlineData("a class with no declaration", true)]
    public void AClassOrStructNameIsRefusedOverAnOwnedValueOnlyWhereItCanBeAnUnnamedBase(string named, bool refused)
    {
        IMistType type = named switch
        {
            "a class declared in Mist" => new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
            "a sealed class" => new ClassType("Text", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsSealed = true } },
            "a struct" => HandBuiltModel.Struct("Meter"),
            _ => u.Top,
        };
        var pattern = Test(type, u.Local("s", type));
        var open = LendingConventionTests.Type("owned type parameter");

        var generic = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("x", open, Holder.Borrowed)), pattern), FlowStepKind.Bind);
        var local = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("e", u.F.Engine)), pattern), FlowStepKind.Bind);

        Assert.Equal(refused ? [RowReason.Shared] : [], UsesFragments.Refused(generic));
        Assert.Equal(refused ? [RowReason.Shared] : [], UsesFragments.Refused(local));
    }

    private SwitchExpression Mixed(IMistType type, Expression owned)
    {
        return Switch(
            UsesFragments.Ref(u.Local("first", p.Boolean)), type,
            Arm(Any(p.Boolean), owned), Arm(Any(p.Boolean), UsesFragments.Ref(u.Local("other", type))));
    }
}