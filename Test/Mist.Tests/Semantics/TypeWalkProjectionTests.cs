using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeWalkProjectionTests
{
    [Fact]
    public void TheRealProjectionKeepsPreorderAndRevisitsSharedNodesAfterAnAliasCycle()
    {
        var leaf = HandBuiltModel.Class("Leaf");
        var alias = new TypeAlias("Alias", "Probe", null, null, new TypeAliasDeclarationNode());
        var pair = new TupleType([alias, leaf]);
        alias.AliasedType = pair;
        var function = new FunctionType([pair], leaf);
        var visited = new List<IMistType>();

        TypeParts.Visit(function, TypePart.Structure | TypePart.AliasTarget, visited.Add);

        Assert.Equal([function, pair, alias, leaf, leaf], visited);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DependenceIsReadByOrdinalEvenWhenDeclarationStorageIsReordered(bool unknownInDependentPosition)
    {
        var definition = UnknownViewDecisionTests.Generic("Array<,>", null, "T", "Length");
        var dependent = definition.TypeParametersList[1];
        dependent.IsDependent = true;
        definition.TypeParametersList.Reverse();
        var ordinary = HandBuiltModel.Class("Known");
        var arguments = unknownInDependentPosition ? new IMistType[] { ordinary, UnknownType.Instance } : [UnknownType.Instance, ordinary];
        var constructed = new ConstructedType(definition, arguments);

        Assert.Equal(!unknownInDependentPosition, TypeParameterOccurrences.BearsUnknown(constructed));
    }

    [Fact]
    public void ChangingOnlyAPackDomainRetainsThePackValueAndUnchangedWalksKeepAllRoots()
    {
        var original = HandBuiltModel.Class("Original");
        var replacement = HandBuiltModel.Class("Replacement");
        var value = new TypePackValue([original]);
        var pack = new LiftedType(original, value);
        var refined = new RefinedType(original, HandBuiltModel.Node());
        IMistType[] roots = [pack, refined, new QualifiedType(original, OwnershipKind.Borrowed), new SpreadType(original),
            new UnionType([original, replacement]), new TupleType([original]), new ConstructedType(original, [replacement]),
            new FunctionType([original], replacement), new LiftedType(original, 3L)];
        const TypePart all = TypePart.Structure | TypePart.Qualification | TypePart.RefinedBase | TypePart.SpreadOperand | TypePart.LiftedDomain | TypePart.PackElement;
        var interner = new TypeInterner();

        Assert.All(roots, root => Assert.Same(root, TypeParts.Rewrite(root, all, interner, part => part)));
        var rewritten = Assert.IsType<LiftedType>(TypeParts.Rewrite(pack, TypePart.LiftedDomain, interner,
            part => ReferenceEquals(part, original) ? replacement : part));

        Assert.Same(value, rewritten.Value);
        Assert.Same(replacement, rewritten.Type);
        Assert.Same(original, Assert.Single(value.Elements));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReconstructingAnArgumentKeepsTheOptionalEnclosingType(bool hasEnclosing)
    {
        var original = HandBuiltModel.Class("Original");
        var replacement = HandBuiltModel.Class("Replacement");
        var enclosing = hasEnclosing ? new ConstructedType(HandBuiltModel.Class("Outer"), []) : null;
        var root = new ConstructedType(HandBuiltModel.Class("Box<>"), [original], enclosing);

        var result = Assert.IsType<ConstructedType>(TypeParts.Rewrite(root, TypePart.Arguments, new TypeInterner(),
            part => ReferenceEquals(part, original) ? replacement : part));

        Assert.Same(enclosing, result.Enclosing);
        Assert.Same(replacement, Assert.Single(result.TypeArguments));
    }

    [Fact]
    public void RebuildingARefinementAndUnionKeepsTheDeclarationAndPredicateAnchor()
    {
        var original = HandBuiltModel.Class("Original");
        var replacement = HandBuiltModel.Class("Replacement");
        var other = HandBuiltModel.Class("Other");
        var refined = new RefinedType(original, HandBuiltModel.Node());
        var union = new UnionType([refined, other]);
        var interner = new TypeInterner();

        var rewritten = Assert.IsType<UnionType>(TypeParts.Rewrite(union, TypePart.Constituent | TypePart.RefinedBase, interner,
            part => ReferenceEquals(part, original) ? replacement : part));

        var narrowed = Assert.Single(rewritten.Constituents.OfType<RefinedType>());
        Assert.Same(refined, narrowed.Declaration);
        Assert.Same(refined.PredicateNode, narrowed.PredicateNode);
        Assert.Same(replacement, narrowed.BaseType);
        Assert.Contains(rewritten.Constituents, part => ReferenceEquals(part, other));
    }

    [Fact]
    public void CollectAddsToTheExistingSetAndAnEnumMentionsItsEnclosingParameters()
    {
        var outer = UnknownViewDecisionTests.Generic("Outer<>", null, "T");
        var unrelated = UnknownViewDecisionTests.Generic("Other<>", null, "T").TypeParametersList[0];
        var enumeration = new EnumType("Choice", "Probe", outer.Scope, outer, null);
        var found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance) { unrelated };

        TypeParameterOccurrences.Collect(enumeration, found);

        Assert.True(found.SetEquals([unrelated, outer.TypeParametersList[0]]));
        Assert.True(TypeParameterOccurrences.Mentions(enumeration, outer.TypeParametersList[0]));
        Assert.False(TypeParameterOccurrences.Mentions(enumeration, unrelated));
    }
}