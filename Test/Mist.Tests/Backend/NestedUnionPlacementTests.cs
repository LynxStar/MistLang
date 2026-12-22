using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NestedUnionPlacementTests
{
    private readonly DeclarationFragments source = new();

    [Theory]
    [InlineData(Accessibility.Public, true)]
    [InlineData(Accessibility.Private, false)]
    public void AnExposedNestedTypesConstructorConstraintIsPartOfTheSignature(Accessibility access, bool exposed)
    {
        var inner = source.Class("Inner<>");
        var argument = Parameter(inner, "T");
        var nested = source.Class("Nested<>", inner, access);
        Parameter(nested, "U").ConstraintsList.Add(new ConstructorConstraint([argument]));

        Assert.Equal(exposed, NestedUnionPlacement.SignatureTypes(inner, exposedOnly: true).Contains(argument));
        Assert.Contains(argument, NestedUnionPlacement.SignatureTypes(inner, exposedOnly: false));
    }

    [Fact]
    public void AnExposedProtectedArgumentPlacesTheCopy_BesideAnUnexposedPrivateOneOfTheSameOwner()
    {
        var outer = source.Class("Outer");
        var hidden = source.Class("Hidden", outer, Accessibility.Private);
        var shown = source.Class("Shown", outer, Accessibility.Protected);
        var inner = source.Class("Inner<,>", source.Class("Middle", outer));
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        Store(inner, Parameter(inner, "B"), Accessibility.Public);

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [hidden, shown]));

        Assert.Equal((outer, Accessibility.Protected), (placement?.Owner, placement?.Access));
    }

    [Theory]
    [InlineData(Accessibility.Public, "Outer", Accessibility.Private)]
    [InlineData(Accessibility.Private, "Middle", Accessibility.Protected)]
    public void AnOuterPrivateArgumentOverrulesAnInnerProtectedOne_OnlyWhenExposed(Accessibility stored, string owner, Accessibility access)
    {
        var outer = source.Class("Outer");
        var outermost = source.Class("Outermost", outer, Accessibility.Private);
        var middle = source.Class("Middle", outer);
        var innermost = source.Class("Innermost", middle, Accessibility.Protected);
        var inner = source.Class("Inner<,>", source.Class("Deep", middle));
        Store(inner, Parameter(inner, "A"), Accessibility.Public);
        Store(inner, Parameter(inner, "B"), stored);

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [innermost, outermost]));

        Assert.Equal((owner, access), (placement?.Owner.Name, placement?.Access));
    }

    [Fact]
    public void AnOuterProtectedArgumentStillPlacesTheCopy_WhenAnInnerOneSitsBesideAnUnexposedPrivateOne()
    {
        var outer = source.Class("Outer");
        var outermost = source.Class("Outermost", outer, Accessibility.Protected);
        var middle = source.Class("Middle", outer);
        var hidden = source.Class("Hidden", middle, Accessibility.Private);
        var innermost = source.Class("Innermost", middle, Accessibility.Protected);
        var inner = source.Class("Inner<,,>", source.Class("Deep", middle));
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        Store(inner, Parameter(inner, "B"), Accessibility.Public);
        Store(inner, Parameter(inner, "C"), Accessibility.Public);

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [hidden, innermost, outermost]));

        Assert.Equal((outer, Accessibility.Protected), (placement?.Owner, placement?.Access));
    }

    [Theory]
    [InlineData("a conformance", false)]
    [InlineData("a nested type's conformance", false)]
    [InlineData("a nested abstract type's conformance", true)]
    [InlineData("a restated default", true)]
    [InlineData("a protected member", true)]
    [InlineData("a protected member of a deriving copy", false)]
    [InlineData("a protected nested type of a deriving copy", false)]
    [InlineData("a protected member of a deriving nested type", false)]
    public void AProtectedArgumentPlacesTheCopyOnlyWhereCSharpChecksItsAccess(string place, bool moves)
    {
        var outer = source.Class("Outer");
        var hidden = source.Class("Hidden", outer, Accessibility.Private);
        var shown = source.Class("Shown", outer, Accessibility.Protected);
        var inner = source.Class("Inner<,>", source.Class("Middle", outer));
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        var argument = Parameter(inner, "B");
        var marks = source.Abstract("Marks<>");
        var mark = Parameter(marks, "T");
        var closing = source.Built.Interner.GetOrCreateConstructedType(marks, [argument]);
        switch(place)
        {
            case "a conformance":
                inner.BaseAbstractTypes.Add(closing);
                break;
            case "a nested type's conformance":
                source.Class("Nested", inner).BaseAbstractTypes.Add(closing);
                break;
            case "a nested abstract type's conformance":
                var contract = new AbstractType("Contract", "Refusal", inner.Scope, inner, null) { Modifiers = Public };
                contract.BaseAbstractTypes.Add(closing);
                inner.NestedTypes.Add(contract);
                break;
            case "a restated default":
                marks.MethodsList.Add(new Method("See", source.Built.Type("Int32"), [new Parameter("value", mark)], Public)
                {
                    DeclaringType = marks,
                    Body = HandBuiltModel.Block(),
                });
                inner.BaseAbstractTypes.Add(closing);
                break;
            case "a protected nested type of a deriving copy":
                inner.BaseType = outer;
                Store(source.Class("Nested", inner, Accessibility.Protected), argument, Accessibility.Public);
                break;
            case "a protected member of a deriving nested type":
                var nested = source.Class("Nested", inner);
                nested.BaseType = outer;
                Store(nested, argument, Accessibility.Protected);
                break;
            default:
                inner.BaseType = moves ? null : outer;
                Store(inner, argument, Accessibility.Protected);
                break;
        }

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [hidden, shown]));

        Assert.Equal(moves ? outer : null, placement?.Owner);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProtectedContainerSheltersTheCopyOnlyInATypeDerivingFromTheArgumentsOwner(bool derives)
    {
        var outer = source.Class("Outer");
        var hidden = source.Class("Hidden", outer, Accessibility.Private);
        var shown = source.Class("Shown", outer, Accessibility.Protected);
        var holder = source.Class("Holder", outer);
        holder.BaseType = derives ? outer : null;
        var inner = source.Class("Inner<,>", source.Class("Middle", holder, Accessibility.Protected));
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        Store(inner, Parameter(inner, "B"), Accessibility.Public);

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [hidden, shown]));

        Assert.Equal(derives ? null : outer, placement?.Owner);
    }

    [Fact]
    public void AnOuterPrivateArgumentNamedOnlyByAConformanceLeavesAnInnerPlacementAlone()
    {
        var outer = source.Class("Outer");
        var outermost = source.Class("Outermost", outer, Accessibility.Private);
        var middle = source.Class("Middle", outer);
        var innermost = source.Class("Innermost", middle, Accessibility.Protected);
        var inner = source.Class("Inner<,>", source.Class("Deep", middle));
        Store(inner, Parameter(inner, "A"), Accessibility.Public);
        var marks = source.Abstract("Marks<>");
        _ = Parameter(marks, "T");
        inner.BaseAbstractTypes.Add(source.Built.Interner.GetOrCreateConstructedType(marks, [Parameter(inner, "B")]));

        var placement = NestedUnionPlacement.ForPayload(source.Built.Interner.GetOrCreateConstructedType(inner, [innermost, outermost]));

        Assert.Equal((middle, Accessibility.Protected), (placement?.Owner, placement?.Access));
    }

    private void Store(ClassType owner, TypeParameter parameter, Accessibility access)
    {
        var union = source.Built.Interner.GetOrCreateUnionType([parameter, source.Built.Type("String")]);
        owner.FieldsList.Add(new Field(parameter.Name, union, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner });
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}