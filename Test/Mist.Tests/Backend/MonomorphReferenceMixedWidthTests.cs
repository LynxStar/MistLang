using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

public sealed class MonomorphReferenceMixedWidthTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, 2, 0)]
    [InlineData(true, false, 0, 1)]
    [InlineData(true, true, 0, 0)]
    public void MethodWidthsCountOnlyPacksInSlotOrder(bool leftEmpty, bool rightEmpty, int leftWidth, int rightWidth)
    {
        var reference = ClosedReference(leftEmpty, rightEmpty);

        Assert.Equal([leftWidth, rightWidth], MonomorphReference.MethodWidths(reference.TypeArguments, Parameters(reference)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, "<First, Apple, Berry, Middle, Last>")]
    [InlineData(true, false, "<First, Middle, Cherry, Last>")]
    [InlineData(true, true, "<First, Middle, Last>")]
    public void SpecializedMethodArgumentsReplaceEachPackInPlace(bool leftEmpty, bool rightEmpty, string expected)
    {
        var reference = ClosedReference(leftEmpty, rightEmpty);

        Assert.Equal(expected, MonomorphReference.SpecializedArguments(reference.TypeArguments, Parameters(reference), Spell));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, "global::Probe.Route_2_0<First, Apple, Berry, Middle, Last>")]
    [InlineData(true, false, "global::Probe.Route_0_1<First, Middle, Cherry, Last>")]
    [InlineData(true, true, "global::Probe.Route_0_0<First, Middle, Last>")]
    public void TypeReferenceNamesTheSpecializationWithArgumentsInPlace(bool leftEmpty, bool rightEmpty, string expected)
    {
        var reference = ClosedReference(leftEmpty, rightEmpty);

        Assert.Equal(expected, MonomorphReference.Emit(reference, Spell));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void MethodWidthsAreUnknownWhenALaterPackIsSymbolic()
    {
        var reference = ForwardedReference(OuterPack());

        Assert.Null(MonomorphReference.MethodWidths(reference.TypeArguments, Parameters(reference)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TypeReferenceDoesNotNameASpecializationWhenALaterPackIsSymbolic()
    {
        var reference = ForwardedReference(OuterPack());

        Assert.Null(MonomorphReference.Emit(reference, Spell));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0, 2, "<First, Apple, Berry, Middle, Before, After, Last>", "global::Probe.Route_2_2<First, Apple, Berry, Middle, Before, After, Last>")]
    [InlineData(2, 4, "<First, Apple, Berry, Middle, Before, T1, T2, After, Last>", "global::Probe.Route_2_4<First, Apple, Berry, Middle, Before, T1, T2, After, Last>")]
    public void InScopeSpreadContributesItsWidthAndElementsAtTheSpreadPosition(
        int outerWidth, int rightWidth, string expectedArguments, string expectedReference)
    {
        var outer = OuterPack();
        var reference = ForwardedReference(outer);
        var parameters = Parameters(reference);
        using var specialization = Monomorph.For([outer], [outerWidth])!.Enter();

        Assert.Equal([2, rightWidth], MonomorphReference.MethodWidths(reference.TypeArguments, parameters));
        Assert.Equal(expectedArguments, MonomorphReference.SpecializedArguments(reference.TypeArguments, parameters, Spell));
        Assert.Equal(expectedReference, MonomorphReference.Emit(reference, Spell));
    }

    private static ConstructedType ClosedReference(bool leftEmpty, bool rightEmpty)
    {
        return Reference(
            leftEmpty ? Pack() : Pack(Named("Apple"), Named("Berry")),
            rightEmpty ? Pack() : Pack(Named("Cherry")));
    }

    private static ConstructedType ForwardedReference(TypeParameter outer)
    {
        return Reference(Pack(Named("Apple"), Named("Berry")), Pack(Named("Before"), new SpreadType(outer), Named("After")));
    }

    private static ConstructedType Reference(LiftedType left, LiftedType right)
    {
        var family = Named("Route<,,,,>");
        family.TypeParametersList.AddRange([
            new TypeParameter("TFirst", 0, family.Scope, family),
            new TypeParameter("TLeft", 1, family.Scope, family) { PackKind = TypePackKind.Bracketed },
            new TypeParameter("TMiddle", 2, family.Scope, family),
            new TypeParameter("TRight", 3, family.Scope, family) { PackKind = TypePackKind.Unbracketed },
            new TypeParameter("TLast", 4, family.Scope, family),
        ]);

        return new ConstructedType(family, [Named("First"), left, Named("Middle"), right, Named("Last")]);
    }

    private static IReadOnlyList<TypeParameter> Parameters(ConstructedType reference)
    {
        return ((ClassType)reference.Definition).TypeParametersList;
    }

    private static ClassType Named(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }

    private static TypeParameter OuterPack()
    {
        return new TypeParameter("TOuter", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
    }

    private static LiftedType Pack(params IMistType[] elements)
    {
        return new LiftedType(Named("Type"), new TypePackValue(elements));
    }

    private static string Spell(IMistType type)
    {
        return type.Name;
    }
}