using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableDeclarationDecisionTests
{
    private readonly StatementUsesFragments s = new();
    private readonly UsesFragments u;
    private readonly LocalVariable e;

    public UsesTableDeclarationDecisionTests()
    {
        u = s.U;
        e = u.Local("e", u.F.Engine);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.Affine)]
    [InlineData(SubstructuralDiscipline.None)]
    public void ABorrowedOwnedStructIsLentItsSourceInPlace(SubstructuralDiscipline discipline)
    {
        var token = UsesFragments.Struct("Token", new MemberModifiers { Discipline = discipline, IsOwned = true });
        _ = OwnedSlotFragments.Hold(token, "Core", u.F.Engine);
        var b = u.Local("b", token, Holder.Borrowed);

        var made = Assert.Single(s.Declared(StatementUsesFragments.Declare(b, UsesFragments.Ref(u.Local("k", token)))));

        Assert.Equal(["k:Borrow", "+b"], StatementUsesFragments.Told(made));
        Assert.Same(b, Assert.Single(made.Uses).Until);
    }

    [Fact]
    public void ACopyableStructLenderIsUnavailableOnlyInsideTheBorrowingBlock()
    {
        var plain = UsesFragments.Struct("Plain", new MemberModifiers { IsOwned = true });
        var field = OwnedSlotFragments.Hold(plain, "Value", u.F.Int32);
        var lender = u.Local("m", plain);
        var lease = u.Local("e", plain, Holder.Borrowed);
        var inside = OwnedSlotFragments.Access(UsesFragments.Ref(lender), field);
        var block = HandBuiltModel.Block(
            StatementUsesFragments.Declare(lease, UsesFragments.Ref(lender)),
            StatementUsesFragments.Run(inside));
        var outside = OwnedSlotFragments.Access(UsesFragments.Ref(lender), field);

        var walked = s.Walk(HandBuiltModel.Block(block, StatementUsesFragments.Run(outside)), lender);

        var refusal = Assert.Single(walked.Uses);
        Assert.Same(inside, refusal.Use.At);
        Assert.Same(lease, refusal.Lent?.Until);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStaticFieldLoanCoversBothSpellingsAndEndsWithItsBlock(bool qualified)
    {
        var plain = UsesFragments.Struct("Plain", new MemberModifiers { IsOwned = true });
        var value = OwnedSlotFragments.Hold(plain, "Value", u.F.Int32);
        var field = new Field("Current", plain, default, new MemberModifiers { IsStatic = true }) { DeclaringType = u.F.Counter };
        var lease = u.Local("e", plain, Holder.Borrowed);

        Expression read(bool throughType)
        {
            return throughType
                ? OwnedSlotFragments.Access(new TypeReferenceExpression(HandBuiltModel.Node(), u.F.Counter), field)
                : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        }

        var inside = OwnedSlotFragments.Access(read(!qualified), value);
        var block = HandBuiltModel.Block(StatementUsesFragments.Declare(lease, read(qualified)), StatementUsesFragments.Run(inside));
        var outside = OwnedSlotFragments.Access(read(!qualified), value);

        var walked = s.Walk(HandBuiltModel.Block(block, StatementUsesFragments.Run(outside)));

        var refusal = Assert.Single(walked.Uses);
        Assert.Same(inside, refusal.Use.At);
        Assert.Same(lease, refusal.Lent?.Until);
        Assert.Empty(walked.Exit.Grants);
    }

    [Theory]
    [InlineData("this")]
    [InlineData("local")]
    [InlineData("array")]
    [InlineData("indexed")]
    [InlineData("fromEnd")]
    public void ALoanOfAnElementOrInstanceFieldHoldsOnlyThatPathUntilBlockExit(string receiver)
    {
        var plain = UsesFragments.Struct("Plain", new MemberModifiers { IsOwned = true });
        var value = OwnedSlotFragments.Hold(plain, "Value", u.F.Int32);
        var box = receiver == "this" ? (ConcreteType)UsesFragments.Struct("Box", new MemberModifiers { IsOwned = true }) : u.F.Counter;
        var field = OwnedSlotFragments.Hold(box, "Current", plain);
        var other = OwnedSlotFragments.Hold(box, "Other", plain);
        var array = new ConstructedType(u.F.Model.Type("Array<,>"), [plain]);
        var owner = u.Local("b", receiver is "array" or "indexed" or "fromEnd" ? array : box);
        var index = u.Local("i", u.F.Int32);
        var second = u.Local("j", u.F.Int32);
        var lease = u.Local("e", plain, Holder.Borrowed);

        Expression source(bool sibling = false)
        {
            var slot = sibling ? other : field;
            return receiver switch
            {
                "this" => new FieldReferenceExpression(HandBuiltModel.Node(), slot),
                "indexed" => new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(owner), UsesFragments.Ref(sibling ? second : index), plain),
                "fromEnd" => new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(owner),
                    sibling ? HandBuiltModel.Literal(u.F.Int32, 1L)
                        : new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Model.Type("Index")), plain),
                "array" => new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(owner),
                    HandBuiltModel.Literal(u.F.Int32, sibling ? 1L : 0L), plain),
                _ => OwnedSlotFragments.Access(UsesFragments.Ref(owner), slot),
            };
        }

        var lender = receiver == "this" ? OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), box), field) : source();
        var inside = OwnedSlotFragments.Access(source(), value);
        var block = HandBuiltModel.Block(StatementUsesFragments.Declare(lease, lender),
            StatementUsesFragments.Run(OwnedSlotFragments.Access(source(true), value)), StatementUsesFragments.Run(inside));
        var outside = OwnedSlotFragments.Access(source(), value);

        var walked = s.Walk(HandBuiltModel.Block(block, StatementUsesFragments.Run(outside)), owner);

        var refusal = Assert.Single(walked.Uses);
        Assert.Same(inside, refusal.Use.At);
        Assert.Same(lease, refusal.Lent?.Until);
        Assert.Empty(walked.Exit.Grants);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadingLeasePreventsABorrowOfTheLenderAndCannotBeReassigned(bool alias)
    {
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var owner = u.Local("owner", plain);
        var lease = alias ? s.Alias("read", plain, true, Holder.ReadonlyRef) : u.Local("read", plain, Holder.Frozen);
        var mutate = u.Method(plain, "Bump", u.F.Int32, ThisTier.Borrowed);
        var target = UsesFragments.Ref(lease);
        var block = HandBuiltModel.Block(StatementUsesFragments.Declare(lease, UsesFragments.Ref(owner)),
            StatementUsesFragments.Run(UsesFragments.Call(mutate, UsesFragments.Ref(owner))),
            StatementUsesFragments.Run(OwnedSlotFragments.Assign(target, UsesFragments.New(plain, null, []))));

        var walked = s.Walk(block, owner);

        var refusal = Assert.Single(walked.Uses);
        Assert.Same(lease, refusal.Lent?.Until);
        Assert.Equal(UseAction.Borrow, refusal.Use.Action);
        Assert.Equal(RowReason.LeaseNameAssigned, Assert.Single(walked.Rows).Reason);
        Assert.Empty(walked.Exit.Grants);
    }

    [Fact]
    public void ABorrowedStructAllowsFieldWritesButCannotBeRebound()
    {
        var plain = UsesFragments.Struct("Plain", new MemberModifiers { IsOwned = true });
        var field = OwnedSlotFragments.Hold(plain, "Value", u.F.Int32);
        var lease = u.Local("e", plain, Holder.Borrowed);
        var target = UsesFragments.Ref(lease);
        var write = OwnedSlotFragments.Assign(OwnedSlotFragments.Access(UsesFragments.Ref(lease), field), HandBuiltModel.Literal(field.Type, 500L));
        var replace = OwnedSlotFragments.Assign(target, UsesFragments.New(plain, null, []));
        var body = HandBuiltModel.Block(StatementUsesFragments.Declare(lease, UsesFragments.Ref(u.Local("m", plain))),
            StatementUsesFragments.Run(write), StatementUsesFragments.Run(replace));

        var walked = s.Walk(body);

        Assert.Empty(walked.Uses);
        var refusal = Assert.Single(walked.Rows);
        Assert.Equal(RowReason.LeaseNameAssigned, refusal.Reason);
        Assert.Same(target, refusal.At);
    }

    [Fact]
    public void ALoopVariableOfAnOrdinaryTypeIsRefusedTheOwnedItemAtTheCollectionAndTheItemEnds()
    {
        var o = u.Local("o", u.Top);
        var collection = UsesFragments.Ref(u.Local("g", u.Gauge));
        var loop = s.Loop(o, collection, HandBuiltModel.Block());

        var round = s.At(FlowStepKind.Introduce, loop, variable: o);
        var refused = Assert.Single(round.SelectMany(call => call.Refused));

        Assert.Equal([["enumerator:Borrow"], ["enumerator:LiveView", "+item"], ["+o", "!Shared"], ["item:End"]], StatementUsesFragments.Told(round));
        Assert.Equal((RowReason.Shared, collection, o), (refused.Reason, refused.At, refused.Subject));
        Assert.Equal((u.F.Engine, u.Top), (refused.ValueType, refused.TargetType));
        Assert.Equal("the enumerated value", refused.ValueRole);
        Assert.Null(refused.ValueName);
    }

    [Fact]
    public void AnOwnedValueDeclaredOrReturnedIntoAnErrorTypeIsNotRefusedAsShared()
    {
        var declared = s.Declared(StatementUsesFragments.Declare(u.Local("x", ErrorType.Instance), UsesFragments.Ref(e)));
        var returned = s.At(FlowStepKind.Evaluate, new ReturnStatement(UsesFragments.Ref(e), ErrorType.Instance));

        Assert.Empty(UsesFragments.Refused(declared));
        Assert.Empty(UsesFragments.Refused(returned));
    }

    [Fact]
    public void ALeaseDeclaredFromAnAssignmentsRefusedValueIsNotRefusedAgain()
    {
        var f = u.Local("f", u.F.Engine, Holder.Frozen);
        var assignment = OwnedSlotFragments.Assign(UsesFragments.Ref(u.Local("a", u.F.Engine)), UsesFragments.Ref(u.Local("b", u.F.Engine)));
        var declared = StatementUsesFragments.Declare(f, assignment);

        var walked = s.Walk(HandBuiltModel.Block(declared));

        Assert.Equal([["+f"]], StatementUsesFragments.Told(s.Declared(declared)));
        Assert.Equal((RowReason.AssignmentValueUsed, assignment), Assert.Single(walked.Rows.Select(row => (row.Reason, row.At))));
    }

    [Theory]
    [InlineData("an owned tuple", "an abstract type")]
    [InlineData("an owned tuple", "an optional abstract type")]
    [InlineData("a lease of a tuple", "an abstract type")]
    [InlineData("a temporary tuple", "an abstract type")]
    public void ATargetOfAnOrdinaryTypeOverAnOwnedElementIsRefusedAsSharedAndTakesNothingFromIt(string source, string declared)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        IMistType type = declared == "an abstract type" ? contract : new UnionType([contract, u.F.Model.Type("Void")]);
        var shared = u.Local("shared", type);
        var n = u.Local("n", u.F.Int32);
        Expression initializer = source switch
        {
            "an owned tuple" => UsesFragments.Ref(u.Local("t", s.Pair)),
            "a lease of a tuple" => UsesFragments.Ref(u.Local("t", s.Pair, Holder.Borrowed)),
            _ => UsesFragments.Call(u.Static("MakePair", s.Pair), null),
        };
        var split = new TupleDeconstructionStatement([shared, n], initializer) { HasExplicitTypes = true };

        var first = s.At(FlowStepKind.Introduce, split, variable: shared);
        var refusal = Assert.Single(first.SelectMany(call => call.Refused));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(initializer, refusal.At);
        Assert.Same(shared, refusal.Subject);
        Assert.Same(u.F.Engine, refusal.ValueType);
        Assert.Same(type, refusal.TargetType);
        Assert.Equal(source == "a temporary tuple" ? [["tmp:Move"], ["+shared", "!Shared"]] : [["+shared", "!Shared"]], StatementUsesFragments.Told(first));
        Assert.Empty(s.At(FlowStepKind.Introduce, split, variable: n).SelectMany(call => call.Refused));
    }

    [Fact]
    public void ATargetOverAnOwnedElementOfATupleLiteralIsRefusedAtThatElement()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var shared = u.Local("shared", contract);
        var element = UsesFragments.Ref(e);
        var literal = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32), element, HandBuiltModel.Literal(u.F.Int32, 2L));
        var split = new TupleDeconstructionStatement([shared, u.Local("n", u.F.Int32)], literal) { HasExplicitTypes = true };

        var refusal = Assert.Single(s.At(FlowStepKind.Introduce, split, variable: shared).SelectMany(call => call.Refused));
        var report = ReportFragments.Single(refusal, s.View(split));

        Assert.Same(element, refusal.At);
        Assert.Equal("MIST0621", report.Descriptor.Number.Value);
        Assert.Same(element.Node, report.At);
        Assert.Equal(["'e'", "Engine", "IPoke"], ReportFragments.Args(report));
    }

    [Fact]
    public void ATargetThatKeepsTheOwnershipOrHoldsNoOwnedValueIsNotRefused()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var kept = new TupleDeconstructionStatement([u.Local("a", u.F.Engine), u.Local("n", u.F.Int32)], UsesFragments.Ref(u.Local("t", s.Pair))) { HasExplicitTypes = true };
        var ordinary = u.Local("p", contract);
        var unowned = UsesFragments.Ref(u.Local("q", OwnedSlotFragments.Tuple(contract, u.F.Int32)));
        var plain = new TupleDeconstructionStatement([ordinary, u.Local("m", u.F.Int32)], unowned) { HasExplicitTypes = true };

        Assert.Equal([["t:Move"], ["+a"]], StatementUsesFragments.Told(s.At(FlowStepKind.Introduce, kept, variable: kept.Targets[0])));
        Assert.Empty(s.At(FlowStepKind.Introduce, kept, variable: kept.Targets[0]).SelectMany(call => call.Refused));
        Assert.Empty(s.At(FlowStepKind.Introduce, plain, variable: ordinary).SelectMany(call => call.Refused));
    }

    [Theory]
    [InlineData("a literal arm")]
    [InlineData("a named arm")]
    public void ATargetOfAnOrdinaryTypeOverAnOwnedElementASwitchSelectsIsRefusedAsShared(string arm)
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var shared = u.Local("shared", contract);
        var element = UsesFragments.Ref(e);
        Expression owned = arm == "a literal arm"
            ? OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32), element, HandBuiltModel.Literal(u.F.Int32, 1L))
            : UsesFragments.Ref(u.Local("t", s.Pair));
        var mixed = OwnedSlotFragments.Tuple(contract, u.F.Int32);
        var split = new TupleDeconstructionStatement([shared, u.Local("n", u.F.Int32)], Either(mixed, owned, UsesFragments.Ref(u.Local("other", mixed)))) { HasExplicitTypes = true };

        var refusal = Assert.Single(s.At(FlowStepKind.Introduce, split, variable: shared).SelectMany(call => call.Refused));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(arm == "a literal arm" ? element : owned, refusal.At);
        Assert.Same(shared, refusal.Subject);
        Assert.Same(u.F.Engine, refusal.ValueType);
        Assert.Same(contract, refusal.TargetType);
    }

    [Fact]
    public void ATargetOverASwitchIsNotRefusedWhereItKeepsTheOwnershipOrNoArmHoldsAnOwnedElement()
    {
        var contract = new AbstractType("IPoke", "Probe", new Scope(null), null, null);
        var unowned = OwnedSlotFragments.Tuple(contract, u.F.Int32);
        var a = u.Local("a", u.F.Engine);
        var ordinary = u.Local("p", contract);
        var kept = new TupleDeconstructionStatement([a, u.Local("n", u.F.Int32)], Either(s.Pair, UsesFragments.Ref(u.Local("t", s.Pair)), UsesFragments.Ref(u.Local("w", s.Pair)))) { HasExplicitTypes = true };
        var plain = new TupleDeconstructionStatement([ordinary, u.Local("m", u.F.Int32)], Either(unowned, UsesFragments.Ref(u.Local("q", unowned)), UsesFragments.Ref(u.Local("r", unowned)))) { HasExplicitTypes = true };

        Assert.Empty(s.At(FlowStepKind.Introduce, kept, variable: a).SelectMany(call => call.Refused));
        Assert.Empty(s.At(FlowStepKind.Introduce, plain, variable: ordinary).SelectMany(call => call.Refused));
    }

    private SwitchExpression Either(IMistType type, Expression first, Expression second)
    {
        var boolean = u.F.Model.Type("Boolean");

        return PatternFragments.Switch(
            UsesFragments.Ref(u.Local("first", boolean)), type,
            PatternFragments.Arm(PatternFragments.Any(boolean), first), PatternFragments.Arm(PatternFragments.Any(boolean), second));
    }
}