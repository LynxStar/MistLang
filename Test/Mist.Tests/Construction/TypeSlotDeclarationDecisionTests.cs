using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeSlotDeclarationDecisionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void ASecondSlotOfTheSameNameIsRefusedWhateverEitherSlotsArity(int firstArity, int secondArity)
    {
        var shape = Shape();
        var builder = Builder();
        var declaration = ParsedSyntax.Parse($$"""
            abstract Shape {
                type Converted{{TypeParameters(firstArity)}};
                type Converted{{TypeParameters(secondArity)}};
            }
            """, MistParser.WithPositions.ParseTypeBodyDeclaration);

        builder.Resolve(((AssociatedTypeMemberMemberDeclarationNode)declaration.Members[0]).AssociatedType, shape);
        builder.Resolve(((AssociatedTypeMemberMemberDeclarationNode)declaration.Members[1]).AssociatedType, shape);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0038", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        var start = diagnostic.Position().Start;
        Assert.Equal((3, 5), (start.Line, start.Column));
        Assert.Contains("'Shape'", diagnostic.Message);
        Assert.Contains("'Converted'", diagnostic.Message);
        Assert.Equal(firstArity, Assert.Single(shape.TypeSlotsList).TypeParametersList.Count);
    }

    [Theory]
    [InlineData("public")]
    [InlineData("private")]
    [InlineData("static")]
    [InlineData("public static")]
    public void ModifiersOnASlotAreRefusedOnceAndTheSlotIsStillDeclared(string written)
    {
        var shape = Shape();
        var slot = ParsedSyntax.Parse($"{written} type Item;", MistParser.WithPositions.ParseAssociatedTypeSlotDeclaration);

        Builder().Resolve(slot, shape);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0039", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        Assert.Equal("Item", Assert.Single(shape.TypeSlotsList).Name);
    }

    [Fact]
    public void DistinctlyNamedSlotsAreAllDeclaredInOrder()
    {
        var shape = Shape();
        var builder = Builder();

        builder.Resolve(Slot("type Item;"), shape);
        builder.Resolve(Slot("type Items;"), shape);
        builder.Resolve(Slot("type Converted<T0>;"), shape);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["Item", "Items", "Converted<>"], shape.TypeSlotsList.Select(slot => slot.Name));
    }

    [Fact]
    public void ADuplicateStillReportsItsModifiersBeforeItsCollision()
    {
        var shape = Shape();
        var builder = Builder();
        shape.TypeSlotsList.Add(new TypeSlot("Item<>", 0, new MemberScope(shape.Scope), shape));
        var duplicate = Slot("public type Item;");

        builder.Resolve(duplicate, shape);

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0039", "MIST0038"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Equal(1, diagnostic.Position().Start.Column));
        Assert.Equal("Item<>", Assert.Single(shape.TypeSlotsList).Name);
    }

    private TypeSlotBuilder Builder()
    {
        return new TypeSlotBuilder(f.Builder, new ConstraintResolver(f.Builder, f.Builder.Resolver));
    }

    private AbstractType Shape()
    {
        return new AbstractType("Shape", "Probe", f.Types, null, null);
    }

    private static AssociatedTypeSlotDeclarationNode Slot(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAssociatedTypeSlotDeclaration);
    }

    private static string TypeParameters(int arity)
    {
        return arity == 0 ? "" : $"<{string.Join(", ", Enumerable.Range(0, arity).Select(i => $"T{i}"))}>";
    }
}