using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class RefinementClosingDefaultEmissionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosingNeedsASpecificSlotValueForItsDefault(bool isStruct)
    {
        var ring = Ring(isStruct);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics);

        Assert.Null(DefaultSynthesis.Expression(slots.Closed(ring, Range())));
        Assert.Contains(".__CreateDefault(7)", DefaultSynthesis.Expression(slots.Closed(ring, slots.Literal(7))), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void StaticStorageDoesNotStampAStructClosingWithAnUnspecifiedRefinementValue()
    {
        var ring = Ring(isStruct: true);
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        var refined = slots.Closed(ring, Range());
        var literal = slots.Closed(ring, slots.Literal(7));

        Assert.Null(StructStamp.ForStaticStorage(refined, diagnostics));
        Assert.Contains(".__CreateDefault(7)", StructStamp.ForStaticStorage(literal, diagnostics), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private MemberType Ring(bool isStruct)
    {
        return HandBuiltSlots.Generic(isStruct ? HandBuiltModel.Struct("Ring<>") : HandBuiltModel.Class("Ring<>"), "N", slots.Int);
    }

    private IMistType Range()
    {
        return new RefinementArgument(slots.Int, slots.ZeroOrPositive, contract: null);
    }
}