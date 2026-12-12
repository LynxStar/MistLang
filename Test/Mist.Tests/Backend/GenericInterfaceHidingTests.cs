using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class GenericInterfaceHidingTests
{
    private readonly ClassType voidType = new("Void", "Standard", new Scope(null), null, null);

    [Fact]
    public void RenamedMethodParameters_HideAfterClosingTheGenericBase()
    {
        var parent = Abstract("IBase<>");
        var item = new TypeParameter("TItem", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(item);
        var inherited = Declare(parent, "TLeft", "TRight");
        inherited.ParametersList.AddRange([
            new Parameter("item", item),
            new Parameter("left", inherited.TypeParametersList[0]),
            new Parameter("right", inherited.TypeParametersList[1]),
        ]);

        var integer = new ClassType("Int32", "Standard", new Scope(null), null, null);
        var child = Abstract("IChild", new ConstructedType(parent, [integer]));
        var restated = Declare(child, "X", "Y");
        restated.ParametersList.AddRange([
            new Parameter("value", integer),
            new Parameter("first", restated.TypeParametersList[0]),
            new Parameter("second", restated.TypeParametersList[1]),
        ]);

        Assert.True(InterfaceHiding.Hides(restated, child));
    }

    [Fact]
    public void SameParameterNamesAtDifferentGenericPositions_DoNotHide()
    {
        var parent = Abstract("IBase");
        var inherited = Declare(parent, "T", "U");
        inherited.ParametersList.Add(new Parameter("value", inherited.TypeParametersList[0]));

        var child = Abstract("IChild", parent);
        var overload = Declare(child, "U", "T");
        overload.ParametersList.Add(new Parameter("value", overload.TypeParametersList[1]));

        Assert.False(InterfaceHiding.Hides(overload, child));
    }

    [Fact]
    public void ExtraMethodTypeParameter_DoesNotHideEvenWithMatchingValueParameter()
    {
        var parent = Abstract("IBase");
        var inherited = Declare(parent, "T");
        inherited.ParametersList.Add(new Parameter("value", inherited.TypeParametersList[0]));

        var child = Abstract("IChild", parent);
        var overload = Declare(child, "U", "V");
        overload.ParametersList.Add(new Parameter("value", overload.TypeParametersList[0]));

        Assert.False(InterfaceHiding.Hides(overload, child));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, true)]
    [InlineData(ByRefDirection.None, false)]
    [InlineData(ByRefDirection.In, false)]
    public void GenericRefParameter_HidesOnlyWithMatchingPassingMode(ByRefDirection direction, bool hides)
    {
        var parent = Abstract("IBase");
        var inherited = Declare(parent, "T");
        inherited.ParametersList.Add(new Parameter("value", inherited.TypeParametersList[0],
            new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)));

        var child = Abstract("IChild", parent);
        var method = Declare(child, "U");
        method.ParametersList.Add(new Parameter("value", method.TypeParametersList[0],
            new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction)));

        Assert.Equal(hides, InterfaceHiding.Hides(method, child));
    }

    private Method Declare(AbstractType owner, params string[] typeParameterNames)
    {
        var method = new Method("Map", voidType, [], default)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        foreach(var name in typeParameterNames)
        {
            method.TypeParametersList.Add(new TypeParameter(name, method.TypeParametersList.Count, method.Scope, owner)
            {
                DeclaringMethod = method,
            });
        }

        owner.MethodsList.Add(method);
        return method;
    }

    private static AbstractType Abstract(string name, params MistType[] bases)
    {
        var type = new AbstractType(name, "Probe", new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
        type.BaseAbstractTypes.AddRange(bases);
        return type;
    }
}