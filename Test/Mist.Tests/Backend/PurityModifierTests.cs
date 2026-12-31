// Tier 3 (Component): what the binder records for a purity spelling, read off the real model builder
// because a member's record combines its own spelling with its type's and, for an accessor, its
// declaration's -- the builder's chain rather than one decision.

using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class PurityModifierTests : ProgramModelProbe
{
    public PurityModifierTests()
        : base("MistPurityModifier_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Fact]
    public void ProgramModel_APureTypeMakesEveryMemberPureAndReadonly()
    {
        var type = TypeIn("public pure class Box { public Box() { } public int M() { return 1; } public static int S() { return 1; } public int P { get { return 1; } } public int this[int i] { get { return i; } } }");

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
        var type = TypeIn("public pure struct Box { public int M() { return 1; } public int P { get { return 1; } } }");

        Assert.True(MethodNamed(type, "M").Modifiers.IsPure);
        Assert.True(MethodNamed(type, "M").Modifiers.IsReadonly);
        Assert.True(type.PropertiesList.Single().Modifiers.IsPure);
    }

    [Fact]
    public void ProgramModel_ALocalTypeMakesItsInstanceMembersLocalAndNothingElse()
    {
        var type = TypeIn("public local class Box { public Box() { } public int M() { return 1; } public static int S() { return 1; } public int P { get { return 1; } } public int this[int i] { get { return i; } } }");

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
        var type = TypeIn("public local readonly class Box { public int M() { return 1; } public static int S() { return 1; } }");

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
        Assert.Empty(BuildRun("", declaration));

        var type = TypeIn(declaration);

        Assert.All(type.FieldsList, field => Assert.True(field.Modifiers.IsReadonly));
        Assert.All(type.FieldsList, field => Assert.False(field.Modifiers.IsPure));
    }

    private ConcreteType TypeIn(string declaration)
    {
        var model = BuildModel("", declaration, "", out var diagnostics);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        return Assert.IsAssignableFrom<ConcreteType>(model.TypesByFQN["Probe.Box"]);
    }

    private static Method MethodNamed(ConcreteType type, string name)
    {
        return type.MethodsList.Single(method => method.Name == name);
    }
}