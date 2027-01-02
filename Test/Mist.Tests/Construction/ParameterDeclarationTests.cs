using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

public sealed class ParameterDeclarationTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("int")]
    [InlineData("uint")]
    [InlineData("long")]
    [InlineData("ulong")]
    [InlineData("short")]
    [InlineData("ushort")]
    [InlineData("byte")]
    [InlineData("sbyte")]
    [InlineData("bool")]
    [InlineData("char")]
    [InlineData("float")]
    [InlineData("double")]
    [InlineData("decimal")]
    [InlineData("string")]
    [InlineData("regex")]
    public void EvenDisallowedPrimitiveDomainsKeepTheirKeyword(string spelling)
    {
        var list = ParsedSyntax.Parse($"<N:{spelling}>", MistParser.WithPositions.ParseTypeParameterList);
        var slot = (DependentTypeParameterTypeParameterNode)list.TypeParameter;
        Assert.Equal(spelling, ParameterDeclarations.Primitive(slot.ValueType));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnnotationUsesTheOrdinalOrFallsBackToTheOriginalLocation(int ordinal)
    {
        var list = ParsedSyntax.Parse("<T, N:float, M:A.B>", MistParser.WithPositions.ParseTypeParameterList);
        Storm.Runtime.SyntaxNode expected = ordinal switch
        {
            0 => list.TypeParameter,
            1 => ((DependentTypeParameterTypeParameterNode)list.TypeParameters[0]).ValueType,
            2 => ((NamedConstraintDependentTypeParameterTypeParameterNode)list.TypeParameters[1]).ConstraintName,
            _ => list,
        };

        Assert.Same(expected, ParameterDomains.Annotation(ordinal, list));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ProjectionAndPackRecoveryPreserveSlotAndDiagnosticOrder(bool marked)
    {
        var prefix = marked ? "@discipline " : "";
        var body = (BodyTypeTypeDeclarationNode)ParsedSyntax.Parse(
            $"{prefix}class Box<T, @discipline T, params A, Type[2]:B, params A, params C> {{ }}",
            MistParser.WithPositions.ParseTypeDeclaration);
        var owner = new ClassType("Box", "Probe", null, null, body) { ProjectionMode = OwnershipKind.Borrowed };
        var diagnostics = new DiagnosticBag();

        TypeParameterPopulator.Populate(owner, owner.Scope, owner, body.TypeBody.TypeParams, diagnostics);

        var slots = owner.TypeParametersList;
        Assert.Equal(Enumerable.Range(0, 6), slots.Select(slot => slot.Ordinal));
        Assert.Equal(marked ? OwnershipKind.Borrowed : null, slots[1].ProjectedOwnership);
        Assert.Equal(TypePackKind.Unbracketed, slots[2].PackKind);
        Assert.Equal(2, slots[3].PackLength);
        Assert.All(slots.Skip(3), slot => Assert.Equal(TypePackKind.Bracketed, slot.PackKind));
        var errors = diagnostics.ToImmutableArray();
        string[] expected = ["MIST0408", "MIST0408", "MIST0404", "MIST0404"];
        Assert.Equal(marked ? expected : ["MIST0685", .. expected], errors.Select(error => error.Number.Value));
        Assert.Contains("'C' is a second bracket-free pack after 'A'", errors[^1].Message);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructResolvedAfterSettlementIsJudgedImmediately(bool admitted)
    {
        var f = new TypeResolutionFragments();
        var shape = HandBuiltModel.Struct("Shape");
        shape.Modifiers = new MemberModifiers { IsReadonly = admitted };
        f.Binding.Register(shape);
        var owner = HandBuiltModel.Class("Owner");
        var list = ParsedSyntax.Parse("<N:Shape>", MistParser.WithPositions.ParseTypeParameterList);
        var domains = new TypeParameterDomainResolver(f.Binding.Builder, f.Resolver, isSettled: true);

        TypeParameterPopulator.Populate(owner, f.Binding.Types, owner, list, f.Binding.Diagnostics, domains);

        Assert.Same(shape, Assert.Single(owner.TypeParametersList).Domain);
        Assert.Equal(admitted ? 0 : 1, f.Binding.Diagnostics.ToImmutableArray().Length);
        shape.Modifiers = new MemberModifiers();
        domains.Settle();
        Assert.Equal("MIST0407", Assert.Single(f.Binding.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SettlementRetainsSuccessesAndNeverRepeatsRefusals()
    {
        var f = new TypeResolutionFragments();
        var bad = HandBuiltModel.Struct("Bad");
        var good = HandBuiltModel.Struct("Good");
        f.Binding.Register(bad);
        f.Binding.Register(good);
        var owner = HandBuiltModel.Class("Owner");
        var list = ParsedSyntax.Parse("<T, X:Bad, Y:Good>", MistParser.WithPositions.ParseTypeParameterList);
        var domains = new TypeParameterDomainResolver(f.Binding.Builder, f.Resolver);
        TypeParameterPopulator.Populate(owner, f.Binding.Types, owner, list, f.Binding.Diagnostics, domains);
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        good.Modifiers = new MemberModifiers { IsReadonly = true };
        domains.Settle();
        Assert.Equal(7, Assert.Single(f.Binding.Diagnostics.ToImmutableArray()).Position().Start.Column);
        Assert.Same(bad, owner.TypeParametersList[1].Domain);
        Assert.Same(good, owner.TypeParametersList[2].Domain);

        good.Modifiers = new MemberModifiers();
        domains.Settle();
        domains.Settle();
        var errors = f.Binding.Diagnostics.ToImmutableArray();
        Assert.Equal([7, 14], errors.Select(error => error.Position().Start.Column));
        Assert.All(errors, error => Assert.Equal("MIST0407", error.Number.Value));
    }
}