using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AbsorbedParameterNameTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("method", true)]
    [InlineData("property", true)]
    [InlineData("field", true)]
    [InlineData("grandparent", true)]
    [InlineData("none", false)]
    [InlineData("own", false)]
    [InlineData("class", false)]
    public void ATypeParameterNamedLikeAMemberItsStructAbsorbsTakesAGeneratedName(string shape, bool renamed)
    {
        ConcreteType root = shape == "class" ? HandBuiltModel.Class("Root") : HandBuiltModel.Struct("Root");
        ConcreteType derived = shape == "class" ? HandBuiltModel.Class("Derived<>") : HandBuiltModel.Struct("Derived<>");
        var middle = HandBuiltModel.Struct("Middle");
        middle.BaseType = root;
        derived.BaseType = shape == "grandparent" ? middle : root;
        var parameter = new TypeParameter("U", 0, derived.Scope, derived);
        derived.TypeParametersList.Add(parameter);
        var integer = model.Type("Int32");
        var owner = shape == "own" ? derived : root;
        switch(shape)
        {
            case "none":
                break;
            case "property":
                owner.PropertiesList.Add(new Property("U", integer, DeclarationFragments.Public) { DeclaringType = owner });
                break;
            case "field":
                owner.FieldsList.Add(new Field("U", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner });
                break;
            default:
                owner.MethodsList.Add(new Method("U", integer, [], DeclarationFragments.Public) { DeclaringType = owner });
                break;
        }

        Assert.Equal(renamed ? "T\u03bb0_0" : "U", DependentCarrierNames.Parameter(parameter));
    }
}