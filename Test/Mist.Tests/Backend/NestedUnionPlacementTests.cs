using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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

    private static TypeParameter Parameter(ClassType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}