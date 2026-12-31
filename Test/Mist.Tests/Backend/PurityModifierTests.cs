using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PurityModifierTests
{
    [Fact]
    public void ProgramModel_APureTypeMakesEveryMemberPureAndReadonly()
    {
        var type = BuildClass("public pure class Box { public Box() { } public int M() { return 1; } public static int S() { return 1; } public int P { get { return 1; } } public int this[int i] { get { return i; } } }");

        MemberModifiers[] members =
        [
            type.ConstructorsList.Single().Modifiers,
            MethodNamed(type, "M").Modifiers,
            MethodNamed(type, "S").Modifiers,
            type.PropertiesList.Single().Modifiers,
            type.IndexersList.Single().Modifiers,
        ];

        Assert.True(type.Modifiers.IsPure);
        Assert.True(type.Modifiers.IsReadonly);
        Assert.All(members, modifiers => Assert.True(modifiers.IsPure));
        Assert.All(members, modifiers => Assert.True(modifiers.IsReadonly));
        Assert.All(members, modifiers => Assert.False(modifiers.IsLocal));
    }

    [Fact]
    public void ProgramModel_APureStructsMembersArePure()
    {
        var fragments = new BindingFragments();
        var type = fragments.BuildStruct("Box", "public pure struct Box { public int M() { return 1; } public int P { get { return 1; } } }");

        Assert.Empty(fragments.Errors());

        Assert.True(MethodNamed(type, "M").Modifiers.IsPure);
        Assert.True(MethodNamed(type, "M").Modifiers.IsReadonly);
        Assert.True(type.PropertiesList.Single().Modifiers.IsPure);
    }

    [Fact]
    public void ProgramModel_ALocalTypeMakesItsInstanceMembersLocalAndNothingElse()
    {
        var type = BuildClass("public local class Box { public Box() { } public int M() { return 1; } public static int S() { return 1; } public int P { get { return 1; } } public int this[int i] { get { return i; } } }");

        Assert.True(type.Modifiers.IsLocal);
        Assert.True(MethodNamed(type, "M").Modifiers.IsLocal);
        Assert.True(type.PropertiesList.Single().Modifiers.IsLocal);
        Assert.True(type.IndexersList.Single().Modifiers.IsLocal);
        Assert.False(type.ConstructorsList.Single().Modifiers.IsLocal);
        Assert.False(MethodNamed(type, "S").Modifiers.IsLocal);
        Assert.False(MethodNamed(type, "M").Modifiers.IsReadonly);
        Assert.False(MethodNamed(type, "M").Modifiers.IsPure);
    }

    [Fact]
    public void ProgramModel_ALocalReadonlyTypeMakesItsInstanceMembersLocalReadonly()
    {
        var type = BuildClass("public local readonly class Box { public int M() { return 1; } public static int S() { return 1; } }");

        Assert.True(type.Modifiers.IsLocal);
        Assert.True(type.Modifiers.IsReadonly);
        Assert.True(MethodNamed(type, "M").Modifiers.IsLocal);
        Assert.True(MethodNamed(type, "M").Modifiers.IsReadonly);
        Assert.False(MethodNamed(type, "M").Modifiers.IsPure);
        Assert.False(MethodNamed(type, "S").Modifiers.IsLocal);
    }

    [Fact]
    public void ProgramModel_APureTypesFieldIsReadonlyAndPromisesNothing()
    {
        var declaration = "public pure class Box { public readonly int Item; public int Other; public pure Box() { Item = 1; Other = 2; } }";
        var fragments = new BindingFragments();
        var type = fragments.BuildClass("Box", declaration);
        BodyBinder.BindDelegate(Assert.Single(type.ConstructorsList), fragments.Builder);

        Assert.Empty(fragments.Diagnostics.Admitted);

        Assert.All(type.FieldsList, field => Assert.True(field.Modifiers.IsReadonly));
        Assert.All(type.FieldsList, field => Assert.False(field.Modifiers.IsPure));
    }

    private static ClassType BuildClass(string declaration)
    {
        var fragments = new BindingFragments();
        var type = fragments.BuildClass("Box", declaration);
        Assert.Empty(fragments.Errors());
        return type;
    }

    private static Method MethodNamed(ConcreteType type, string name)
    {
        return type.MethodsList.Single(method => method.Name == name);
    }
}