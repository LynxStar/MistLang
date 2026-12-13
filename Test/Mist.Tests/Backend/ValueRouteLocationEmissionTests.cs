using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// A location passed by reference whose path reaches a member through a value of a value-routed type keeps its place:
/// the capture that member's access owns is evaluated outside it, once, after what C# evaluates before the location,
/// never by wrapping the location (runtime-dependent-values <em>The value route</em>; MIST-2250). The owner here is a
/// struct field reached through a class, as <c>c.P.X</c> is when <c>c</c> closes <c>Cl</c> with a capture.
/// </summary>
[Trait("Tier", "2")]
public sealed class ValueRouteLocationEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly TypeParameter capacity;
    private readonly ClassType store;
    private readonly StructType tally;
    private readonly Field tallyField;
    private readonly Field countField;
    private readonly SlotCapture capture;

    public ValueRouteLocationEmissionTests()
    {
        _ = Ring(slots, out capacity);
        store = HandBuiltModel.Class("Store");
        tally = HandBuiltModel.Struct("Tally");
        tallyField = new Field("tally", tally, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = store };
        countField = new Field("count", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = tally };
        capture = Capture(slots, Count(slots));
    }

    [Fact]
    public void AReplaceEvaluatesItsValueThenTheCaptureAndPassesTheFieldByReference()
    {
        var make = Static("Make", slots.Int);
        using var routes = SlotRoutes.Enter([capacity]);

        ReplaceExpression replace()
        {
            return new ReplaceExpression(HandBuiltModel.Node(), Located("box", capture), Call(make, [], [], []), slots.Int);
        }

        Assert.Equal(
            "(Make() switch { var __e1 => (p.Count switch { _ => global::MistExchange.Replace<int>(__e1, ref box.tally.count) }) })",
            Emit(replace()));
        Assert.Equal(
            ["int __e1 = Make();", "_ = p.Count;", "int old = global::MistExchange.Replace<int>(__e1, ref box.tally.count);"],
            Statements(new LocalDeclarationStatement(new LocalVariable("old", slots.Int), replace())));
    }

    [Fact]
    public void ATakeEvaluatesTheCaptureAheadOfItsSource()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var taken = new ReplaceExpression(HandBuiltModel.Node(), Located("box", capture), HandBuiltModel.Literal(slots.Int, 0L), slots.Int, isTake: true);

        Assert.Equal(
            ["_ = p.Count;", "int t = global::MistExchange.Replace<int>(0, ref box.tally.count);"],
            Statements(new LocalDeclarationStatement(new LocalVariable("t", slots.Int), taken)));
    }

    [Fact]
    public void ASwapEvaluatesEachOperandsCaptureInOrderAndPassesBothByReference()
    {
        var second = Capture(slots, Count(slots, "q"), "q.Count");
        using var routes = SlotRoutes.Enter([capacity]);
        var swap = new SwapExpression(HandBuiltModel.Node(), Located("box", capture), Located("other", second), slots.Refinements.Built.Type("Void"));

        Assert.Equal(
            ["_ = p.Count;", "_ = q.Count;", "global::MistExchange.Swap(ref box.tally.count, ref other.tally.count);"],
            Statements(HandBuiltRefinements.Evaluate(swap)));
    }

    [Fact]
    public void AnArgumentPassedByReferenceAndACompoundAssignmentKeepTheirPlace()
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var inc = Static("Inc", nothing, new Parameter("x", slots.Int, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));
        using var routes = SlotRoutes.Enter([capacity]);
        var add = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Located("box", capture), BinaryOperatorKind.Add, HandBuiltModel.Literal(slots.Int, 3L), slots.Int, null, IncrementForm.None);

        Assert.Equal(["_ = p.Count;", "Inc(ref box.tally.count);"], Statements(HandBuiltRefinements.Evaluate(Call(inc, [], [Located("box", capture)], [slots.Int]))));
        Assert.Equal(["_ = p.Count;", "box.tally.count += 3;"], Statements(HandBuiltRefinements.Evaluate(add)));
    }

    private MemberAccessExpression Located(string receiver, SlotCapture owned)
    {
        var held = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(store, receiver), "tally", tally, member: new FieldResult(tallyField, store, []))
        {
            Captures = [owned],
        };

        return new MemberAccessExpression(HandBuiltModel.Node(), held, "count", slots.Int, member: new FieldResult(countField, tally, []));
    }
}