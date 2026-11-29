using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// At the call site a slot borrow writes <c>ref</c> (ownership-v3 Requirement 7.6), names a location declared with exactly
/// the parameter's type (7.3), which assignability then leaves alone, and names an Owning_Slot (7.4, 7.5); a constructor
/// reads a field it lends before assigning it (7.3), directly or through a local function, and a member that lends a field
/// of <c>this</c>, a copyable one or one reached through a <c>ref</c> local over a local standing for <c>this</c>, needs borrowed
/// access.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotBorrowCallSiteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly ClassType special;
    private readonly Field next;
    private readonly Field count;
    private readonly Method rotate;
    private readonly Method bump;

    public SlotBorrowCallSiteTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        special = Class("Special", new MemberModifiers { IsOwned = true });
        special.BaseType = session;
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
        rotate = Static("Rotate", f.Void, Slot("s", session));
        bump = Static("Bump", f.Void, Slot("n", f.Int32));
    }

    [Fact]
    public void ASlotBorrowWrittenWithoutRefIsRefused()
    {
        var o = Local("o", session, OwnershipKind.Owned);

        AssertAt37("MIST0578", Sites(Declare(o, New(session)), Run(Lend(rotate, written: false, Ref(o, 37)))));
        Assert.Empty(Sites(Declare(o, New(session)), Run(Lend(rotate, written: true, Ref(o)))));
    }

    [Fact]
    public void ALocationOfAnotherDeclaredTypeIsRefusedOnce()
    {
        var s = Local("s", special, OwnershipKind.Owned);

        var optional = new UnionType([session, f.Void]);
        var n = Local("n", optional, OwnershipKind.Owned);

        AssertAt37("MIST0577", Sites(Declare(s, New(special)), Run(Lend(rotate, written: true, Ref(s, 37)))));
        AssertAt37("MIST0577", Sites(Declare(n, New(session)), Run(Lend(rotate, written: true, new LocalReferenceExpression(HandBuiltModel.Node(37), n, session)))));
    }

    [Fact]
    public void AssignabilityLeavesASlotBorrowPositionToTheSlotRule()
    {
        var n = Local("n", f.Int32);
        var take = Static("Take", f.Void, Tiered("s", session, OwnershipKind.Borrowed));
        Statement declared = Declare(n, HandBuiltModel.Literal(f.Int32, 1));

        Assert.Empty(f.Model.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(declared, Run(Lend(rotate, written: true, Ref(n, 37))))));
        Assert.NotEmpty(f.Model.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(declared, Run(Lend(take, written: false, Ref(n, 37))))));
    }

    [Fact]
    public void ABorrowedParametersOwnLocationIsNoOwningSlotButItsFieldIs()
    {
        var b = Bound(Tiered("b", session, OwnershipKind.Borrowed));

        AssertAt37("MIST0576", Sites(Run(Lend(rotate, written: true, Ref(b, 37)))));
        Assert.Empty(Sites(Run(Lend(rotate, written: true, Access(Ref(b), next)))));
    }

    [Fact]
    public void AFrozenParametersFieldIsNoOwningSlot()
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Frozen));

        AssertAt37("MIST0576", Sites(Run(Lend(rotate, written: true, Access(Ref(c), next, 37)))));
        AssertAt37("MIST0576", Sites(Run(Lend(bump, written: true, Access(Ref(c), count, 37)))));
    }

    [Fact]
    public void ACopyableLocalAndAnOwnedOnesCopyableFieldAreOwningSlots()
    {
        var n = Local("n", f.Int32);
        var o = Local("o", session, OwnershipKind.Owned);

        Assert.Empty(Sites(Declare(n, HandBuiltModel.Literal(f.Int32, 1)), Declare(o, New(session)), Run(Lend(bump, written: true, Ref(n))), Run(Lend(bump, written: true, Access(Ref(o), count)))));
    }

    [Fact]
    public void AConstructorReadsABareFieldItLendsBeforeAssigningIt()
    {
        var before = Constructed(Run(Lend(rotate, written: true, new FieldReferenceExpression(HandBuiltModel.Node(37), next))), Run(Assign(Read(next), New(session))));
        var after = Constructed(Run(Assign(Read(next), New(session))), Run(Lend(rotate, written: true, Read(next))));

        Assert.Contains(before, found => found.Number.Value == "MIST0222" && Assert.IsType<SourceRange>(found.Location).Offset == 37);
        Assert.DoesNotContain(after, found => found.Number.Value == "MIST0222");
    }

    [Fact]
    public void AConstructorCallsALocalFunctionThatLendsAFieldOnlyOnceTheFieldIsAssigned()
    {
        var prime = new Method("Prime", f.Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(Run(Lend(rotate, written: true, Read(next)))) };
        var call = new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(37), prime), [], f.Void, prime, []);
        var before = Constructed(new LocalFunctionStatement(prime, []), Run(call), Run(Assign(Read(next), New(session))));
        var after = Constructed(new LocalFunctionStatement(prime, []), Run(Assign(Read(next), New(session))), Run(Call(prime)));

        Assert.Contains(before, found => found.Number.Value == "MIST0221" && Assert.IsType<SourceRange>(found.Location).Offset == 37);
        Assert.DoesNotContain(after, found => found.Number.Value == "MIST0221");
    }

    [Fact]
    public void AMemberLendingAFieldOfThisNeedsBorrowedAccessCopyableOrNot()
    {
        var tiers = new Mist.ProgramAnalysis.ThisTiers();
        var look = Static("Look", f.Void, Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var inc = Static("Inc", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted)));

        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Tick", null, Run(Lend(bump, written: true, Access(This(session), count))))));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Inc", null, Run(Lend(inc, written: true, Access(This(session), count))))));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Spin", null, Run(Lend(rotate, written: true, Access(This(session), next))))));
        Assert.True(tiers.Inferred(f.Body(session, "Peek", null, Run(Lend(look, written: false, Access(This(session), count))))) < ThisTier.Borrowed);
    }

    [Fact]
    public void AWriteThroughARefLocalOverALocalStandingForThisIsAWriteOfThis()
    {
        var tiers = new Mist.ProgramAnalysis.ThisTiers();
        var look = Static("Look", f.Void, Tiered("n", f.Int32, OwnershipKind.Unrestricted));

        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Replace", null, ThroughAlias(r => Run(Assign(Access(Ref(r), next), New(session)))))));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Set", null, ThroughAlias(r => Run(Assign(Access(Ref(r), count), HandBuiltModel.Literal(f.Int32, 8)))))));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Spin", null, ThroughAlias(r => Run(Lend(rotate, written: true, Access(Ref(r), next)))))));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(f.Body(session, "Tick", null, ThroughAlias(r => Run(Lend(bump, written: true, Access(Ref(r), count)))))));
        Assert.True(tiers.Inferred(f.Body(session, "Peek", null, ThroughAlias(r => Run(Lend(look, written: false, Access(Ref(r), count)))))) < ThisTier.Borrowed);
    }

    [Fact]
    public void ARefLocalOverAFieldOfThisLentByRefIsThatFieldOfThis()
    {
        var tiers = new Mist.ProgramAnalysis.ThisTiers();
        var r = new LocalVariable("r", session) { IsRef = true, IsReadonly = true };
        var member = f.Body(session, "Clear", null, Declare(r, Access(This(session), next)), Run(Lend(rotate, written: true, Ref(r, 37))));

        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(member));
        Assert.Empty(f.Model.Analyze(new SlotBorrowAnalyzer(), member.Body!, member: member));
    }

    [Fact]
    public void TierAnalysisJudgesAFieldLentBySlotBorrowAsAnyBorrowedLend()
    {
        var c = Bound(Tiered("c", session, OwnershipKind.Frozen));
        var peek = Static("Peek", f.Void, Tiered("b", session, OwnershipKind.Borrowed));

        Assert.Equal("MIST0230", Assert.Single(f.Model.Analyze(new TierAnalyzer(), HandBuiltModel.Block(Run(Lend(rotate, written: true, Access(Ref(c), next, 37)))))).Number.Value);
        Assert.Contains(
            f.Model.Analyze(new TierAnalyzer(), HandBuiltModel.Block(Run(Lend(peek, written: false, Access(Ref(c), next, 37))))),
            found => Assert.IsType<SourceRange>(found.Location).Offset == 37);
    }

    private Statement[] ThroughAlias(Func<LocalVariable, Statement> use)
    {
        var t = Local("t", session, infers: true);
        var r = new LocalVariable("r", session) { IsRef = true };

        return [Declare(t, This(session)), Declare(r, Ref(t)), use(r)];
    }

    private IReadOnlyList<Diagnostic> Constructed(params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var constructor = new Constructor("Session", session, [], DeclarationFragments.Public) { DeclaringType = session, Body = body, DeclarationNode = HandBuiltModel.Node() };

        return f.Model.Analyze(new DefiniteAssignmentAnalyzer(), body, owner: session, member: constructor);
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found)
    {
        var refused = Assert.Single(found);
        Assert.Equal(number, refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Sites(params Statement[] statements)
    {
        return f.Model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static Parameter Slot(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Lend(Method method, bool written, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            WrittenRef = [.. method.ParametersList.Select(parameter => written && parameter.Modifier.IsRef)],
        };
    }
}