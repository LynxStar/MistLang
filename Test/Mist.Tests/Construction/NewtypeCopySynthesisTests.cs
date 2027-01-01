using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

public sealed class NewtypeCopySynthesisTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("struct")]
    [InlineData("readonly class")]
    [InlineData("intrinsic")]
    public void ACopyableSourceProducesAnImplicitExitAndAnExplicitEntry(string shape)
    {
        var source = shape == "struct" ? (ConcreteType)HandBuiltModel.Struct("Value") : HandBuiltModel.Class("Value");
        source.Modifiers = DeclarationFragments.Public with { IsReadonly = shape != "struct", IsIntrinsic = shape == "intrinsic" };
        var clone = HandBuiltModel.Struct("Renamed");
        clone.CloneSource = source;
        clone.CloneSourceType = source;

        NewtypeConversions.Synthesize(clone, built.Interner);

        Assert.Collection(clone.CastOperatorsList,
            exit =>
            {
                Assert.True(exit is { CopiesClone: true, IsImplicit: true });
                Assert.Same(source, exit.TargetType);
                Assert.Same(clone, exit.SourceParameter.Type);
            },
            enter =>
            {
                Assert.True(enter is { CopiesClone: true, IsImplicit: false });
                Assert.Same(clone, enter.TargetType);
                Assert.Same(source, enter.SourceParameter.Type);
            });
        if(shape == "intrinsic")
        {
            var field = Assert.Single(clone.FieldsList);
            Assert.Equal("Value", field.Name);
            Assert.Same(source, field.Type);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecursiveRenamedSlotIsRecordedWithoutCopyOperators(bool closesSource)
    {
        var node = HandBuiltModel.Class("Node<>");
        node.Modifiers = DeclarationFragments.Public with { IsReadonly = true };
        var t = new TypeParameter("T", 0, node.Scope, node);
        node.TypeParametersList.Add(t);
        var open = built.Interner.GetOrCreateConstructedType(node, [t]);
        var declared = new Property("Next", Optional(open), DeclarationFragments.Public) { DeclaringType = node };
        node.PropertiesList.Add(declared);

        var chain = HandBuiltModel.Class(closesSource ? "IntChain" : "Chain<>");
        var c = new TypeParameter("C", 0, chain.Scope, chain);
        if(!closesSource)
        {
            chain.TypeParametersList.Add(c);
        }

        var source = closesSource ? built.Interner.GetOrCreateConstructedType(node, [built.Type("Int32")])
            : built.Interner.GetOrCreateConstructedType(node, [c]);
        var renamed = closesSource ? (IMistType)chain : built.Interner.GetOrCreateConstructedType(chain, [c]);
        var next = new Property("Next", Optional(renamed), DeclarationFragments.Public) { DeclaringType = chain };
        chain.PropertiesList.Add(next);
        chain.CloneSource = node;
        chain.CloneSourceType = source;

        NewtypeConversions.Synthesize(chain, built.Interner);

        Assert.Empty(chain.CastOperatorsList);
        var unheld = Assert.IsType<UnheldCopy>(chain.UnheldCopy);
        Assert.Equal("Next", unheld.Member);
        Assert.Same(next.Type, unheld.Renamed);
        Assert.True(ConversionRelation.IsIdentity(Optional(source), unheld.Declared));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATypeDefiningAPackReceivesNoCopyOperators()
    {
        var source = HandBuiltModel.Struct("Tagged<,>");
        source.TypeParametersList.Add(new TypeParameter("T", 0, source.Scope, source));
        source.TypeParametersList.Add(new TypeParameter("Rest", 1, source.Scope, source) { PackKind = TypePackKind.Unbracketed });
        var clone = HandBuiltModel.Struct("Packed<,>");
        var t = new TypeParameter("T", 0, clone.Scope, clone);
        var rest = new TypeParameter("Rest", 1, clone.Scope, clone) { PackKind = TypePackKind.Unbracketed };
        clone.TypeParametersList.AddRange([t, rest]);
        clone.CloneSource = source;
        clone.CloneSourceType = built.Interner.GetOrCreateConstructedType(source, [t, rest]);

        NewtypeConversions.Synthesize(clone, built.Interner);

        Assert.Empty(clone.CastOperatorsList);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClassWithADerivedCloneOnlyCopiesExplicitly()
    {
        var source = HandBuiltModel.Class("Cell");
        source.Modifiers = DeclarationFragments.Public;
        source.DerivedClone = new Method("Clone", source, [], DeclarationFragments.Public)
        {
            DeclaringType = source,
            IsDerivedClone = true,
        };
        var clone = HandBuiltModel.Class("Renamed");
        clone.CloneSource = source;
        clone.CloneSourceType = source;

        NewtypeConversions.Synthesize(clone, built.Interner);
        Assert.Empty(clone.CastOperatorsList);

        NewtypeConversions.SynthesizeDerived(clone, built.Interner);

        Assert.Equal(2, clone.CastOperatorsList.Count);
        Assert.All(clone.CastOperatorsList, copy => Assert.True(copy is { CopiesClone: true, CopiesDerivedClone: true, IsImplicit: false }));
    }

    private IMistType Optional(IMistType type)
    {
        return built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
    }
}