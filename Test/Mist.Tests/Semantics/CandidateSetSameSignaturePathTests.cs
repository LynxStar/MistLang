using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CandidateSetSameSignaturePathTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASameSignatureMergeKeepsTheWinningDeclarationsOrderedPath(bool fartherIsAbstract)
    {
        MemberType fartherOwner = fartherIsAbstract
            ? new AbstractType("Slot<>", "Probe", new Scope(null), null, null)
            : HandBuiltModel.Class("Base<>");
        var fartherParameter = AddTypeParameter(fartherOwner, "TBase");
        var nearerOwner = HandBuiltModel.Class("Near<>");
        var nearerParameter = AddTypeParameter(nearerOwner, "TNear");
        var fartherConstruction = new ConstructedType(fartherOwner, [nearerParameter]);

        var bridge = HandBuiltModel.Class("Bridge<>");
        var bridgeParameter = AddTypeParameter(bridge, "TBridge");
        var nearerConstruction = new ConstructedType(nearerOwner, [bridgeParameter]);
        var bridgeConstruction = new ConstructedType(bridge, [HandBuiltModel.Class("Reading")]);

        var argument = HandBuiltModel.Class("Arg");
        var nearer = Map(nearerOwner, argument, nearerParameter);
        var farther = Map(fartherOwner, argument, fartherParameter);
        var candidates = new CandidateSet();
        candidates.Add(new MethodGroupResult([nearer], new Dictionary<Method, IReadOnlyList<ConstructedType>>
        {
            [nearer] = [bridgeConstruction, nearerConstruction],
        }), depth: 2);
        candidates.Add(new MethodGroupResult([farther], new Dictionary<Method, IReadOnlyList<ConstructedType>>
        {
            [farther] = [bridgeConstruction, nearerConstruction, fartherConstruction],
        }), depth: 3);

        var group = Assert.IsType<MethodGroupResult>(candidates.Resolve());

        var winner = fartherIsAbstract ? nearer : farther;
        Assert.Same(winner, Assert.Single(group.Methods));
        Assert.NotNull(group.Paths);
        var entry = Assert.Single(group.Paths);
        Assert.Same(winner, entry.Key);
        Assert.Equal<ConstructedType>(fartherIsAbstract
            ? [bridgeConstruction, nearerConstruction]
            : [bridgeConstruction, nearerConstruction, fartherConstruction], entry.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCloneAnAncestorDerives_NeverStandsForTheNearerTypesOwn(bool nearerIsDerived)
    {
        var root = HandBuiltModel.Struct("Root");
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;
        var nearer = Clone(leaf, nearerIsDerived);
        var candidates = new CandidateSet();
        candidates.Add(new MethodGroupResult([nearer]), depth: 1);
        candidates.Add(new MethodGroupResult([Clone(root, isDerived: true)]), depth: 2);

        Assert.Same(nearer, Assert.Single(Assert.IsType<MethodGroupResult>(candidates.Resolve()).Methods));
    }

    private static Method Clone(StructType owner, bool isDerived)
    {
        return new Method("Clone", owner, [], DeclarationFragments.Public) { DeclaringType = owner, IsDerivedClone = isDerived };
    }

    private static TypeParameter AddTypeParameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private static Method Map(MemberType owner, IMistType argument, IMistType result)
    {
        return new Method("Map", result, [new Parameter("value", argument)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
        };
    }
}