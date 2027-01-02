using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class AbstractTypeConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void TheRealBuilderPublishesLaterSlotsBeforeMemberSignaturesThroughTheSelectedHelper()
    {
        var type = Shape("abstract Shape { Item Read(); Item Value { get; } Item this[Int32 index] { get; } type Item; }");
        var builder = new AbstractTypeBuilder(f.Builder, f.Builder.Resolver);

        builder.Prepare(type);
        var slot = Assert.Single(type.TypeSlotsList);
        builder.Build(type);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(slot, Assert.Single(type.TypeSlotsList));
        Assert.Same(slot, Assert.Single(type.MethodsList).ReturnType);
        Assert.Same(slot, Assert.Single(type.PropertiesList).Type);
        Assert.Same(slot, Assert.Single(type.IndexersList).Type);
        var target = typeof(AbstractTypeConstructionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(AbstractDeclaration).Assembly.GetName().Name);
        Assert.Equal(target, typeof(TypeSlotDeclaration).Assembly.GetName().Name);
    }

    [Fact]
    public void RefusedMembersKeepTheirWrittenAnchorsAndLaterMembersStillBuild()
    {
        var type = Shape("""
            abstract Shape {
                Int32 stored;
                Shape() { }
                default { stored = zero }
                Int32 Read();
            }
            """);

        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(type);

        var diagnostics = f.Diagnostics.Admitted;
        Assert.Equal(["MIST0335", "MIST0335", "MIST0335"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal([(2, 5), (3, 5), (4, 5)], diagnostics.Select(diagnostic => (diagnostic.Position().Start.Line, diagnostic.Position().Start.Column)));
        Assert.Equal("Read", Assert.Single(type.MethodsList).Name);
    }

    [Fact]
    public void SlotParametersHaveTheirOwnScopeAndBoundsKeepEnclosingAndLocalIdentity()
    {
        var type = Shape("abstract Shape<T> { type Item<T> : T where T : class; type Other : T; }");
        var outer = new TypeParameter("T", 0, type.Scope, type);
        type.TypeParametersList.Add(outer);

        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Prepare(type);

        Assert.Empty(f.Diagnostics.Admitted);
        var slot = type.TypeSlotsList[0];
        var local = Assert.Single(slot.TypeParametersList);
        Assert.NotSame(type.Scope, slot.Scope);
        Assert.Same(type.Scope, slot.Scope.Parent);
        Assert.Same(slot, local.DeclaringType);
        Assert.Same(local, Assert.IsType<TypeConstraint>(Assert.Single(slot.ConstraintsList)).ConstraintType);
        Assert.Equal(TypeParameterConstraintKind.Class, Assert.Single(local.ConstraintsList).Kind);
        Assert.Same(outer, Assert.IsType<TypeConstraint>(Assert.Single(type.TypeSlotsList[1].ConstraintsList)).ConstraintType);
        Assert.Equal([0, 1], type.TypeSlotsList.Select(item => item.Ordinal));
    }

    [Fact]
    public void UnresolvedBoundsKeepTheirAnchorsAndDoNotPreventSlotPublication()
    {
        var type = Shape("""
            abstract Shape {
                type Lost : Missing;
                type Generic<T> : class where T : Missing;
                type Last;
            }
            """);

        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Prepare(type);

        var diagnostics = f.Diagnostics.Admitted;
        Assert.Equal(["MIST0298", "MIST0298"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal([(2, 17), (3, 39)], diagnostics.Select(diagnostic => (diagnostic.Position().Start.Line, diagnostic.Position().Start.Column)));
        Assert.Equal(["Lost", "Generic<>", "Last"], type.TypeSlotsList.Select(slot => slot.Name));
    }

    private AbstractType Shape(string text)
    {
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration);
        return new AbstractType("Shape", "Probe", f.Types, null, declaration);
    }
}