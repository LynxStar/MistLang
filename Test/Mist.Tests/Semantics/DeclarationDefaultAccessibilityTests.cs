using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DeclarationDefaultAccessibilityTests
{
    [Fact]
    public void ConstructorWithNoAccessModifier_IsPublic()
    {
        var node = ParsedSyntax.Parse("Bare(int slot) { }", MistParser.WithPositions.ParseConstructorDeclaration);
        Assert.Equal(Accessibility.Public, ModifierBuilder.Build(node, new DiagnosticBag(), HandBuiltModel.Class("Bare")).Accessibility);
    }

    [Fact]
    public void StructConstructorWithNoAccessModifier_IsPublic()
    {
        var node = ParsedSyntax.Parse("BareStruct(int slot) { }", MistParser.WithPositions.ParseConstructorDeclaration);
        Assert.Equal(Accessibility.Public, ModifierBuilder.Build(node, new DiagnosticBag(), HandBuiltModel.Struct("BareStruct")).Accessibility);
    }

    [Fact]
    public void ConstructorSpelledPrivate_StaysPrivate()
    {
        var node = ParsedSyntax.Parse("private Spelled() { }", MistParser.WithPositions.ParseConstructorDeclaration);
        Assert.Equal(Accessibility.Private, ModifierBuilder.Build(node, new DiagnosticBag(), HandBuiltModel.Class("Spelled")).Accessibility);
    }

    [Fact]
    public void MethodWithNoAccessModifier_StaysPrivate()
    {
        var node = ParsedSyntax.Parse("int Read() { return 0; }", MistParser.WithPositions.ParseMethodDeclaration);
        Assert.Equal(Accessibility.Private, ModifierBuilder.Build(node, new DiagnosticBag(), HandBuiltModel.Class("Bare")).Accessibility);
    }

    [Fact]
    public void FieldWithNoAccessModifier_StaysPrivate()
    {
        var node = ParsedSyntax.Parse("int slot;", MistParser.WithPositions.ParseFieldDeclaration);
        Assert.Equal(Accessibility.Private, ModifierBuilder.Build(node, new DiagnosticBag(), HandBuiltModel.Class("Bare")).Accessibility);
    }
}