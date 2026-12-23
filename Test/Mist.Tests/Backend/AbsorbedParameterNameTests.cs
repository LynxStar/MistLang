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

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, false, false)]
    public void AnAbstractsDefaultNamedLikeATypeParameterTakesTheNameInsteadOfIt(bool isStruct, bool throughParent, bool hasBody, bool renamed)
    {
        var integer = model.Type("Int32");
        var root = new AbstractType("IRoot", "Probe", new Scope(null), null, null);
        var slot = new Method("U", integer, [], DeclarationFragments.Public) { DeclaringType = root, Body = hasBody ? HandBuiltModel.Block() : null };
        root.MethodsList.Add(slot);
        var child = new AbstractType("IChild", "Probe", new Scope(null), null, null);
        child.BaseAbstractTypes.Add(root);
        ConcreteType type = isStruct ? HandBuiltModel.Struct("Holder<,>") : HandBuiltModel.Class("Holder<,>");
        type.BaseAbstractTypes.Add(throughParent ? child : root);
        var ordinary = new TypeParameter("U", 0, type.Scope, type);
        var dependent = new TypeParameter("U", 1, type.Scope, type) { IsDependent = true, Domain = integer };

        Assert.Equal(renamed ? "T\u03bb0_0" : "U", DependentCarrierNames.Parameter(ordinary));
        Assert.Equal("TU", DependentCarrierNames.Parameter(dependent));
        Assert.Equal(renamed ? "U\u03bbvalue" : "U", DependentCarrierNames.ValuePropertyName(dependent));
    }
}