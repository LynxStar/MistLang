using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A switch returned where the return type's length names a readonly parameter, judged through the
/// refinement analyzer over a hand-built body: each arm meets that one value with the facts in hand where the
/// arm was evaluated, which still hold its creation's length after the arms join (runtime-dependent-values
/// Requirements 2 and 8.7).
/// </summary>
[Trait("Tier", "2")]
public sealed class OperandSlotFlowTests
{
    private static readonly ParameterModifier Readonly = new(IsReadonly: true, IsRef: false, OwnershipKind.Unrestricted);

    private readonly HandBuiltSlots slots = new();
    private readonly Method sized;
    private readonly LocalVariable n;
    private readonly LocalVariable m;
    private readonly LocalVariable k;

    public OperandSlotFlowTests()
    {
        slots.Array.TypeParametersList[1].Domain = slots.ZeroOrPositive;
        _ = slots.Refinements.Built.Model.RegisterType(slots.Array);
        var length = new Parameter("n", slots.ZeroOrPositive, Readonly);
        var other = new Parameter("m", slots.ZeroOrPositive);
        var key = new Parameter("k", slots.Int);
        var returned = slots.ArrayOf(new ParameterValue(length, slots.Int, HandBuiltModel.Node(4)));
        sized = new Method("Sized", returned, [length, other, key], new MemberModifiers()) { DeclarationNode = HandBuiltModel.Node(2) };
        n = new LocalVariable("n", length.Type) { Parameter = length, IsReadonly = true };
        m = new LocalVariable("m", other.Type) { Parameter = other };
        k = new LocalVariable("k", key.Type) { Parameter = key };
    }

    private IReadOnlyList<Diagnostic> Returned(Expression first, Expression second)
    {
        var unknown = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var switched = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(k),
            [
                new SwitchArm(HandBuiltModel.Node(), slots.Refinements.Compare(slots.Int, ComparisonKind.Equal, 1L), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), null, second),
            ],
            slots.ArrayOf(unknown));

        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(new ReturnStatement(switched, sized.ReturnType)), member: sized);
    }

    [Fact]
    public void ASwitchWhoseArmsAreEachCreatedWithTheParametersValueIsProvenAgainstIt()
    {
        Assert.Empty(Returned(slots.Create(slots.Capture(n)), slots.Create(slots.Capture(n))));
    }

    [Fact]
    public void AnArmCreatedWithAnotherValueIsRefusedByItsOwnLength()
    {
        var refused = Assert.Single(Returned(slots.Create(slots.Capture(n)), slots.Create(slots.Capture(m))));

        Assert.Equal("MIST0626", refused.Number.Value);
        Assert.Contains("'int[m]' is not proven to be 'int[n]': 'm' and 'n' are not proven identical", refused.Message, StringComparison.Ordinal);
    }
}