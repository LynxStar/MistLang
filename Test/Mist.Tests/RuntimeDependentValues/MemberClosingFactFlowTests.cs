using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A value read from a member typed with its owner's slot, judged by the refinement analyzer over hand-built
/// bodies: the member's read carries the owner's slot as a fact, so a method reached through it, or through a
/// local it was copied into, is proven by the owner's creation (runtime-dependent-values Requirement 7.6,
/// flow-sensitive-refinement-inference Requirement 2). A <c>??</c> is an operation the flow spec does not
/// name, so its result carries what its type says and nothing more (flow-sensitive-refinement-inference
/// Requirement 2 item 6).
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberClosingFactFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly MemberType holder;
    private readonly Field member;
    private readonly LocalVariable n;
    private readonly LocalVariable m;
    private int position = 100;

    public MemberClosingFactFlowTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        capacity = ring.TypeParametersList[0];
        holder = HandBuiltSlots.Generic(HandBuiltModel.Class("Hd<>"), "K", slots.ZeroOrPositive);
        member = new Field("F2", slots.Closed(ring, holder.TypeParametersList[0]), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder };
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        n = new LocalVariable("n", range);
        m = new LocalVariable("m", range);
    }

    private IMistType Void => slots.Refinements.Built.Type("Void");

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static void Refused(IReadOnlyList<Diagnostic> diagnostics, string message)
    {
        var refused = Assert.Single(diagnostics);
        Assert.Equal("MIST0626", refused.Number.Value);
        Assert.Contains(message, refused.Message, StringComparison.Ordinal);
    }

    private SlotCapture Own(Expression receiver, TypeParameter slot, string name)
    {
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slots.Int, member: new TypeResult(slot));
        return new SlotCapture(name, slots.ZeroOrPositive, slots.Int, read, ++position);
    }

    private NewExpression Created(MemberType definition, LocalVariable length)
    {
        var made = slots.Capture(length, slots.Int);
        return new NewExpression(HandBuiltModel.Node(), slots.Closed(definition, made.Value), [], null, [], []) { Captures = [made] };
    }

    private (LocalDeclarationStatement Declared, LocalVariable Holder) HolderOf(LocalVariable length)
    {
        var created = Created(holder, length);
        var h = new LocalVariable("h", created.Type);
        return (HandBuiltSlots.Declare(h, created), h);
    }

    private MemberAccessExpression Reached(LocalVariable h)
    {
        var read = HandBuiltRefinements.Read(h);
        var k = Own(read, holder.TypeParametersList[0], "h.K");
        return new MemberAccessExpression(HandBuiltModel.Node(), read, member.Name, slots.Closed(ring, k.Value), member: new FieldResult(member, holder, [])) { Captures = [k] };
    }

    private ExpressionStatement Load(Expression receiver, string name, LocalVariable length)
    {
        var own = Own(receiver, capacity, name);
        var method = new Method("Load", Void, [new Parameter("items", slots.ArrayOf(capacity))], new MemberModifiers()) { DeclaringType = ring };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Load", Void) { Captures = [own] };
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [slots.Create(slots.Capture(length))], Void, method, [slots.ArrayOf(own.Value)]));
    }

    [Fact]
    public void AMethodReachedThroughAMemberTypedWithItsOwnersSlotIsProvenByTheOwnersCreation()
    {
        var (declared, h) = HolderOf(m);

        Assert.Empty(Analyze(declared, Load(Reached(h), "h.F2.Capacity", m)));
        Refused(Analyze(declared, Load(Reached(h), "h.F2.Capacity", n)), "'int[n]' is not proven to be 'int[h.F2.Capacity]': 'n' and 'h.F2.Capacity' are not proven identical (fails when m <= n - 1)");
    }

    [Fact]
    public void ALocalCopiedFromAMemberTypedWithItsOwnersSlotKeepsTheOwnersSlotAsAFact()
    {
        var (declared, h) = HolderOf(m);
        var reached = Reached(h);
        var r = new LocalVariable("r", reached.Type);
        var copied = HandBuiltSlots.Declare(r, reached);

        Assert.Empty(Analyze(declared, copied, Load(HandBuiltRefinements.Read(r), "r.Capacity", m)));
        Refused(Analyze(declared, copied, Load(HandBuiltRefinements.Read(r), "r.Capacity", n)), "'n' and 'r.Capacity' are not proven identical (fails when m <= n - 1)");
    }

    [Fact]
    public void ALocalDeclaredWithAClosingIsMetByRefinementAndTakesNoFactFromACoalescingInitializer()
    {
        var made = slots.Capture(m, slots.Int);
        var closed = slots.Closed(ring, made.Value);
        var a = new LocalVariable("a", slots.Refinements.Built.Interner.GetOrCreateUnionType([closed, Void]));
        var b = new LocalVariable("b", closed);
        var coalesced = new CoalesceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), Created(ring, m), closed);
        var body = new Statement[] { HandBuiltSlots.Declare(a, Created(ring, m), made), HandBuiltSlots.Declare(b, coalesced, made) };

        Assert.Empty(Analyze(body));
        Refused(Analyze([.. body, Load(HandBuiltRefinements.Read(b), "b.Capacity", m)]), "'m' and 'b.Capacity' are not proven identical");
    }
}