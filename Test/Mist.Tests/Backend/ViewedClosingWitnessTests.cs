using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ViewedClosingWitnessTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType ring;
    private readonly ClassType tester;
    private readonly TypeParameter t;

    public ViewedClosingWitnessTests()
    {
        ring = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Ring<>"), "N", slots.Int);
        tester = Generic("Tester<>");
        t = tester.TypeParametersList[0];
    }

    [Fact]
    public void AWitnessOfAStructClosingAdmitsEveryCSharpTypeOfTheStruct()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Contains("(__v is Probe.Ringǀ __w1 && __w1.__N == (int)__s[0])", BodyEmitter.Witness(Three(), null), StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessedArgumentOfAStructClosingIsReadFromTheStructAndNotItsInterface()
    {
        ring.TypeParametersList.Add(new TypeParameter("U", 1, ring.Scope, ring));
        using var routes = SlotRoutes.Enter([ring.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([t, ring.TypeParametersList[1]]);
        using var anchors = SlotAnchors.Enter([]);

        Assert.Contains("__w1.ǀAs<Const_3>().__closing_U.Same([])", BodyEmitter.Witness(slots.Closed(ring, slots.Literal(3), slots.Int), null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "__v is Probe.Ringǀ ? (object)((Probe.Ringǀ)__v).ǀAs<Const_3>() : __v")]
    [InlineData(true, "((Probe.Ringǀ)__v).ǀAs<Anchor_Integral_Min_Max>())")]
    public void AWitnessEntersABoxedStructAtTheTypeTheClosingHolds(bool inUnion, string entered)
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var anchors = SlotAnchors.Enter([]);
        IMistType closing = inUnion ? new UnionType([Three(), slots.Refinements.String]) : Three();

        Assert.DoesNotContain(entered, BodyEmitter.Witness(closing, null), StringComparison.Ordinal);

        using var held = HeldUnions.Enter([], [t], seen: [t]);

        Assert.Contains(entered, BodyEmitter.Witness(closing, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unknown", true, true)]
    [InlineData("abstract", true, true)]
    [InlineData("abstract", false, false)]
    [InlineData("another parameter", true, true)]
    [InlineData("the parameter", true, false)]
    [InlineData("optional of the parameter", true, false)]
    public void ATestThatBindsAParameterFilledWithAStructEntersAValueHeldAsAnotherType(string subject, bool filled, bool enters)
    {
        IMistType held = subject switch
        {
            "unknown" => UnknownType.Instance,
            "abstract" => new DeclarationFragments().Abstract("IShow"),
            "another parameter" => new TypeParameter("U", 0, new Scope(null), null),
            "the parameter" => t,
            _ => new UnionType([t, slots.Refinements.Built.Type("Void")]),
        };
        using var parameters = HeldUnions.Enter([], [t], seen: filled ? [t] : []);

        Assert.Equal(enters, HeldUnions.Entered(new TypeTestPattern(HandBuiltModel.Node(), t, new LocalVariable("bound", t)), held) is not null);
    }

    private ConstructedType Three()
    {
        return slots.Closed(ring, slots.Literal(3));
    }
}