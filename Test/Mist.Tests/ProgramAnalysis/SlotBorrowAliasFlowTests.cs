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
/// A copyable field written through a <c>ref</c> local is written as the field it names, so its holder's leases judge it
/// (ownership-v3 Requirement 7.3 and 9.4), as they judge a bare <c>ref</c> lend of it; a slot whose holder a callee also
/// receives through its <c>with</c> clause is not lent to it, while a nested call may lend a field beside a frozen sibling;
/// and a fault the read of the argument already reports draws no second complaint.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotBorrowAliasFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field count;
    private readonly Method rotate;
    private readonly Method bump;

    public SlotBorrowAliasFlowTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
        rotate = Static("Rotate", f.Void, Slot("s", session));
        bump = Static("Bump", f.Void, Slot("n", f.Int32));
    }

    [Fact]
    public void ACopyableFieldLentThroughARefLocalIsAWriteItsFrozenHolderRefuses()
    {
        var h = Owned("h");
        var r = Alias("r");
        var v = Local("v", session, OwnershipKind.Frozen);
        var w = Local("w", session, OwnershipKind.Frozen);

        AssertAt37("MIST0229", Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), count)), Declare(v, Ref(h)), Run(Lend(bump, Ref(r, 37)))));
        Assert.Empty(Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), count)), Declare(w, Access(Ref(h), next)), Run(Lend(bump, Ref(r)))));
    }

    [Fact]
    public void ACopyableFieldLentThroughARefLocalIsNotLentToACallThatFreezesItsHolder()
    {
        var h = Owned("h");
        var r = Alias("r");
        var look = Static("Look", f.Void, Tiered("c", session, OwnershipKind.Frozen), Slot("n", f.Int32));

        AssertAt37("MIST0229", Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), count)), Run(Lend(look, Ref(h), Ref(r, 37)))));
    }

    [Fact]
    public void AStoreThroughARefLocalIsAWriteItsFrozenHolderRefuses()
    {
        var h = Owned("h");
        var r = Alias("r");
        var v = Local("v", session, OwnershipKind.Frozen);
        var eight = HandBuiltModel.Literal(f.Int32, 8);

        AssertAt37("MIST0229", Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), count)), Declare(v, Ref(h)), Run(Assign(Ref(r, 37), eight))));
        Assert.Empty(Flow(Declare(h, New(session)), Declare(r, Access(Ref(h), count)), Run(Assign(Ref(r), eight)), Declare(v, Ref(h))));
    }

    [Fact]
    public void AFieldOfThisLentThroughARefLocalIsAWriteAFrozenAliasOfThisRefuses()
    {
        var me = Local("me", session, OwnershipKind.Frozen);
        var r = Alias("r");
        var member = f.Body(session, "Tick", null, Declare(me, This(session)), Declare(r, Access(This(session), count)), Run(Lend(bump, Ref(r, 37))));

        AssertAt37("MIST0229", f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member));
    }

    [Fact]
    public void ACopyableFieldLentByBareRefIsAWriteItsFrozenHolderRefuses()
    {
        var o = Owned("o");
        var v = Local("v", session, OwnershipKind.Frozen);
        var w = Local("w", session, OwnershipKind.Frozen);
        var inc = Static("Inc", f.Void, new Parameter("n", f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        AssertAt37("MIST0229", Flow(Declare(o, New(session)), Declare(v, Ref(o)), Run(Lend(inc, Access(Ref(o, 37), count)))));
        Assert.Empty(Flow(Declare(o, New(session)), Declare(w, Access(Ref(o), next)), Run(Lend(inc, Access(Ref(o), count)))));
    }

    [Fact]
    public void AFieldOfAnInstalledHolderIsNotLentToACalleeThatAlsoTakesTheHolderAsItsContext()
    {
        var h = Owned("h");
        var spin = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), rotate), [Access(Ref(h), next, 37)], f.Void, rotate, [session])
        {
            WrittenRef = [true],
            ContextTypes = [session],
        };
        var installed = new WithBlockStatement(Ref(h), HandBuiltModel.Block(Run(spin)));
        var plain = new WithBlockStatement(Ref(h), HandBuiltModel.Block(Run(Lend(rotate, Access(Ref(h), next)))));

        AssertAt37("MIST0479", Flow(Declare(h, New(session)), installed));
        Assert.Empty(Flow(Declare(h, New(session)), plain));
    }

    [Fact]
    public void ALeasedOwnerLentAsItsSlotIsRefusedOnce()
    {
        var a = Owned("a");
        var v = Local("v", session, OwnershipKind.Borrowed);

        Assert.Equal(["MIST0229", "MIST0229"], Flow(Declare(a, New(session)), Declare(v, Ref(a)), Run(Lend(rotate, Ref(a, 37)))).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ACopyableFieldLentByANestedCallBesideItsFrozenSiblingIsAdmitted()
    {
        var h = Owned("h");
        var record = Static("Record", f.Void, Tiered("s", session, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var tally = Static("Tally", f.Int32, Slot("n", f.Int32));

        Assert.Empty(Flow(Declare(h, New(session)), Run(Lend(record, Access(Ref(h), next), Lend(tally, Access(Ref(h), count))))));
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found)
    {
        var refused = Assert.Single(found);
        Assert.Equal(number, refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private LocalVariable Owned(string name)
    {
        return Local(name, session, OwnershipKind.Owned);
    }

    private LocalVariable Alias(string name)
    {
        return new LocalVariable(name, f.Int32) { IsRef = true };
    }

    private static Parameter Slot(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Lend(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            WrittenRef = [.. method.ParametersList.Select(parameter => parameter.Modifier.IsRef)],
        };
    }
}