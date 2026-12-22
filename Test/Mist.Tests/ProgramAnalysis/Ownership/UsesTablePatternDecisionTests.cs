using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData("a class declared in Mist", false, false)]
    [InlineData("a sealed class", false, false)]
    [InlineData("a struct", false, false)]
    [InlineData("System.Object", true, true)]
    [InlineData("System.ValueType", true, false)]
    [InlineData("System.Exception", false, false)]
    [InlineData("System.Enum", false, false)]
    [InlineData("System.Delegate", false, false)]
    [InlineData("System.MulticastDelegate", false, false)]
    public void AClassOrStructNameIsRefusedOverAnOwnedValueOnlyWhereItCanBeAnUnnamedBaseOfThatValue(string named, bool overParameter, bool overClass)
    {
        IMistType type = named switch
        {
            "a class declared in Mist" => new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
            "a sealed class" => new ClassType("Text", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsSealed = true } },
            "a struct" => HandBuiltModel.Struct("Meter"),
            _ => new ClassType(named["System.".Length..], "System", new Scope(null), null, null),
        };
        var pattern = Test(type, u.Local("s", type));
        var open = LendingConventionTests.Type("owned type parameter");

        var generic = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("x", open, Holder.Borrowed)), pattern), FlowStepKind.Bind);
        var local = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("e", u.F.Engine)), pattern), FlowStepKind.Bind);
        var selected = u.At(pattern, p.Is(Mixed(u.Top, UsesFragments.Ref(u.Local("e", u.F.Engine))), pattern), FlowStepKind.Bind);

        Assert.Equal(overParameter ? [RowReason.Shared] : [], UsesFragments.Refused(generic));
        Assert.Equal(overClass ? [RowReason.Shared] : [], UsesFragments.Refused(local));
        Assert.Equal(overClass ? [RowReason.Shared] : [], UsesFragments.Refused(selected));
    }

    [Theory]
    [InlineData("a type test")]
    [InlineData("a catch-all")]
    [InlineData("a nested position")]
    [InlineData("a switch arm")]
    public void AnOwnedElementOfATupleASwitchSelectsIsRefusedAsSharedUnderAnAbstractName(string bound)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var name = u.Local("p", contract);
        Pattern pattern = bound == "a catch-all" ? Any(contract, name) : Test(contract, name);
        var (tuple, yielded) = Pair(pattern, contract, u.F.Engine, UsesFragments.Ref(u.Local("e", u.F.Engine)), nested: bound == "a nested position");
        Expression root = bound == "a switch arm"
            ? Switch(yielded, u.F.Int32, Arm(tuple, HandBuiltModel.Literal(u.F.Int32, 1L)), Arm(Any(yielded.Type), HandBuiltModel.Literal(u.F.Int32, 0L)))
            : p.Is(yielded, tuple);

        var bind = Assert.Single(u.At(pattern, root, FlowStepKind.Bind));
        var refusal = Assert.Single(bind.Refused);

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(pattern, refusal.At);
        Assert.Same(name, refusal.Subject);
        Assert.Same(u.F.Engine, refusal.ValueType);
        Assert.Same(contract, refusal.TargetType);
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(name), Assert.Single(bind.Starts));
    }

    [Theory]
    [InlineData("a local", false)]
    [InlineData("a local", true)]
    [InlineData("a value a switch selects", false)]
    [InlineData("a value a switch selects", true)]
    [InlineData("an element of a tuple a switch selects", false)]
    [InlineData("an element of a tuple a switch selects", true)]
    public void ASealedOwnedValueIsRefusedUnderAnAbstractNameOnlyWhereItsDeclarationNamesThatType(string matched, bool named)
    {
        var contract = new AbstractType("ILoud", "Probe", new Scope(null), null, null);
        var shut = OwnedSlotFragments.Class("Shut", new MemberModifiers { IsOwned = true, IsSealed = true });
        if(named)
        {
            shut.BaseAbstractTypes.Add(contract);
        }

        var pattern = Test(contract, u.Local("l", contract));
        var e = UsesFragments.Ref(u.Local("e", shut));
        var (tuple, yielded) = Pair(pattern, contract, shut, e, nested: false);
        var root = matched switch
        {
            "a local" => p.Is(e, pattern),
            "a value a switch selects" => p.Is(Mixed(contract, e), pattern),
            _ => p.Is(yielded, tuple),
        };

        Assert.Equal(named ? [RowReason.Shared] : [], UsesFragments.Refused(u.At(pattern, root, FlowStepKind.Bind)));
    }

    [Fact]
    public void ANameThatKeepsTheOwnershipOrIsAnOrdinaryClassIsNotRefusedAtAPositionOfATupleASwitchSelects()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var plain = new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var kept = Test(u.F.Engine, u.Local("n", u.F.Engine, Holder.Borrowed));
        var ordinary = Test(plain, u.Local("z", plain));
        var shared = Test(contract, u.Local("p", contract));
        var mixed = OwnedSlotFragments.Tuple(contract, u.F.Int32);
        var unowned = Tuple(mixed, null, false, shared, Any(u.F.Int32));

        var lease = Pair(kept, contract, u.F.Engine, UsesFragments.Ref(u.Local("e", u.F.Engine)), nested: false);
        var other = Pair(ordinary, contract, u.F.Engine, UsesFragments.Ref(u.Local("e", u.F.Engine)), nested: false);
        var noOwnedArm = p.Is(Mixed(mixed, UsesFragments.Ref(u.Local("q", mixed))), unowned);

        Assert.DoesNotContain(RowReason.Shared, UsesFragments.Refused(u.At(kept, p.Is(lease.Yielded, lease.Tuple), FlowStepKind.Bind)));
        Assert.Empty(UsesFragments.Refused(u.At(ordinary, p.Is(other.Yielded, other.Tuple), FlowStepKind.Bind)));
        Assert.Empty(UsesFragments.Refused(u.At(shared, noOwnedArm, FlowStepKind.Bind)));
    }

    [Theory]
    [InlineData("a function", false, false)]
    [InlineData("a tuple of ordinary elements", false, false)]
    [InlineData("a tuple with a type parameter", true, false)]
    [InlineData("a union of ordinary members", false, false)]
    [InlineData("a union with an abstract member", true, true)]
    public void AFunctionTupleOrUnionNameIsRefusedOnlyWhereAnOwnedValueCanBeOfIt(string named, bool overParameter, bool overClass)
    {
        var plain = new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        IMistType type = named switch
        {
            "a function" => new FunctionType([], u.F.Int32),
            "a tuple of ordinary elements" => OwnedSlotFragments.Tuple(u.F.Int32, u.F.Int32),
            "a tuple with a type parameter" => OwnedSlotFragments.Tuple(new TypeParameter("U", 0, new Scope(null), null), u.F.Int32),
            "a union of ordinary members" => new UnionType([plain, u.Text]),
            _ => new UnionType([new AbstractType("IPoke", "Probe", new Scope(null), null, null), u.Text]),
        };
        var pattern = Test(type, u.Local("s", type));
        var open = LendingConventionTests.Type("owned type parameter");

        var generic = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("x", open, Holder.Borrowed)), pattern), FlowStepKind.Bind);
        var selected = u.At(pattern, p.Is(Mixed(u.Top, UsesFragments.Ref(u.Local("e", u.F.Engine))), pattern), FlowStepKind.Bind);

        Assert.Equal(overParameter ? [RowReason.Shared] : [], UsesFragments.Refused(generic));
        Assert.Equal(overClass ? [RowReason.Shared] : [], UsesFragments.Refused(selected));
    }

    [Theory]
    [InlineData("a tuple", "declared in Mist", false)]
    [InlineData("a tuple", "supplied by .NET", true)]
    [InlineData("an array", "declared in Mist", false)]
    [InlineData("an array", "supplied by .NET", true)]
    [InlineData("an array", "listed by the array's declaration", true)]
    public void ATupleOrAnArrayASwitchSelectsIsRefusedUnderAnAbstractNameOnlyWhereItCanBeOfThatType(string held, string contract, bool refused)
    {
        var (array, listed) = Arrays();
        IMistType name = contract switch
        {
            "declared in Mist" => new AbstractType("IPoke", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
            "supplied by .NET" => new AbstractType("IStructuralEquatable", "System.Collections", new Scope(null), null, null),
            _ => new ConstructedType(listed, [u.Text]),
        };
        IMistType value = held == "a tuple" ? OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32) : array(u.F.Engine);
        var pattern = Test(name, u.Local("s", name));

        var selected = u.At(pattern, p.Is(Mixed(u.Top, UsesFragments.Ref(u.Local("t", value))), pattern), FlowStepKind.Bind);

        Assert.Equal(refused ? [RowReason.Shared] : [], UsesFragments.Refused(selected));
    }

    [Theory]
    [InlineData("an abstract type", "an owned class", true, true)]
    [InlineData("an abstract type", "an owned struct", false, true)]
    [InlineData("System.Object", "an owned class", true, true)]
    [InlineData("a class declared in Mist", "an owned class", false, false)]
    public void AnArrayNameIsRefusedOnlyOverAnArrayWhoseElementIsHeldByReferenceAndCanBeTheNamesElement(string named, string element, bool overArray, bool overParameter)
    {
        var (array, _) = Arrays();
        IMistType item = named switch
        {
            "an abstract type" => new AbstractType("IPoke", "Probe", new Scope(null), null, null),
            "System.Object" => new ClassType("Object", "System", new Scope(null), null, null),
            _ => new ClassType("Plain", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
        };
        var name = array(item);
        var value = array(element == "an owned class" ? u.F.Engine : LendingConventionTests.Type("linear struct"));
        var pattern = Test(name, u.Local("s", name));
        var open = LendingConventionTests.Type("owned type parameter");

        var selected = u.At(pattern, p.Is(Mixed(u.Top, UsesFragments.Ref(u.Local("a", value))), pattern), FlowStepKind.Bind);
        var generic = u.At(pattern, p.Is(UsesFragments.Ref(u.Local("x", open, Holder.Borrowed)), pattern), FlowStepKind.Bind);

        Assert.Equal(overArray ? [RowReason.Shared] : [], UsesFragments.Refused(selected));
        Assert.Equal(overParameter ? [RowReason.Shared] : [], UsesFragments.Refused(generic));
    }

    [Theory]
    [InlineData("an owned struct", true)]
    [InlineData("a tuple", true)]
    [InlineData("an owned type parameter", true)]
    [InlineData("an owned class", false)]
    [InlineData("an array", false)]
    [InlineData("an owned type parameter constrained class", false)]
    public void SystemValueTypeIsRefusedOnlyOverAnOwnedValueThatCanBeHeldInPlace(string held, bool refused)
    {
        var type = new ClassType("ValueType", "System", new Scope(null), null, null);
        var pattern = Test(type, u.Local("v", type));
        var value = held switch
        {
            "an owned struct" => LendingConventionTests.Type("linear struct"),
            "a tuple" => OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32),
            "an owned class" => u.F.Engine,
            "an array" => Arrays().Of(u.F.Engine),
            _ => LendingConventionTests.Type("owned type parameter"),
        };
        if(held == "an owned type parameter constrained class")
        {
            ((TypeParameter)value).ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        Expression scrutinee = value is TypeParameter
            ? UsesFragments.Ref(u.Local("x", value, Holder.Borrowed))
            : Mixed(u.Top, UsesFragments.Ref(u.Local("t", value)));

        Assert.Equal(refused ? [RowReason.Shared] : [], UsesFragments.Refused(u.At(pattern, p.Is(scrutinee, pattern), FlowStepKind.Bind)));
    }

    [Theory]
    [InlineData("the same positions", true)]
    [InlineData("an ordinary position the value cannot be", false)]
    [InlineData("another length", false)]
    public void ATupleNameIsRefusedOverATupleASwitchSelectsOnlyWhereEveryElementCanBeItsPosition(string named, bool refused)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var name = named switch
        {
            "the same positions" => OwnedSlotFragments.Tuple(contract, u.F.Int32),
            "an ordinary position the value cannot be" => OwnedSlotFragments.Tuple(contract, HandBuiltModel.Struct("Meter")),
            _ => OwnedSlotFragments.Tuple(contract, u.F.Int32, u.F.Int32),
        };
        var value = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var pattern = Test(name, u.Local("w", name));

        var selected = u.At(pattern, p.Is(Mixed(u.Top, UsesFragments.Ref(u.Local("t", value))), pattern), FlowStepKind.Bind);

        Assert.Equal(refused ? [RowReason.Shared] : [], UsesFragments.Refused(selected));
    }

    private (Func<IMistType, ConstructedType> Of, AbstractType Listed) Arrays()
    {
        var listed = new AbstractType("IEnumerable<>", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        _ = DeclarationFragments.Parameter(listed, listed.Scope, "TElement");
        var definition = new ClassType("Array<,>", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        definition.BaseAbstractTypes.Add(new ConstructedType(listed, [DeclarationFragments.Parameter(definition, definition.Scope, "TValue")]));

        return (element => new ConstructedType(definition, [element, u.F.Model.Interner.GetOrCreateUnknownValue(u.F.Int32)]), listed);
    }

    private (TuplePattern Tuple, SwitchExpression Yielded) Pair(Pattern pattern, IMistType name, IMistType owned, Expression element, bool nested)
    {
        var mixed = OwnedSlotFragments.Tuple(name, u.F.Int32);
        var tuple = Tuple(mixed, null, false, pattern, Any(u.F.Int32));
        var literal = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(owned, u.F.Int32), element, HandBuiltModel.Literal(u.F.Int32, 1L));

        if(!nested)
        {
            return (tuple, Mixed(mixed, literal));
        }

        var outer = OwnedSlotFragments.Tuple(mixed, u.F.Int32);
        var holder = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(literal.Type, u.F.Int32), literal, HandBuiltModel.Literal(u.F.Int32, 5L));

        return (Tuple(outer, null, false, tuple, Any(u.F.Int32)), Mixed(outer, holder));
    }

    private SwitchExpression Mixed(IMistType type, Expression owned)
    {
        return Switch(
            UsesFragments.Ref(u.Local("first", p.Boolean)), type,
            Arm(Any(p.Boolean), owned), Arm(Any(p.Boolean), UsesFragments.Ref(u.Local("other", type))));
    }
}