using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class TypeSlotResolutionTests
{
    private readonly AbstractType owner = new("IBag", "Probe", new Scope(null), null, null);
    private readonly TypeSlot slot;

    public TypeSlotResolutionTests()
    {
        slot = new TypeSlot("Item", 0, owner.Scope, owner);
        owner.TypeSlotsList.Add(slot);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void UnresolvedAliasAndWrongArityMemberDoNotHideALaterMatch(bool hasMatch)
    {
        var host = HandBuiltModel.Class("Host");
        var generic = HandBuiltModel.Class("Item<>");
        generic.TypeParametersList.Add(new TypeParameter("T", 0, generic.Scope, generic));
        host.NestedTypes.AddRange([new TypeAlias("Item", "Probe", host.Scope, host, null!), generic]);
        var item = HandBuiltModel.Class("Item");
        if(hasMatch)
        {
            host.NestedTypes.Add(item);
        }

        Assert.Same(hasMatch ? item : null, SlotResolution.DeclaredFiller(slot, host));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyTheFirstReachedAbstractIsCompletedOnEarlyExit()
    {
        var receiver = new TypeParameter("T", 0, owner.Scope, null);
        var other = new AbstractType("IOther", "Probe", owner.Scope, null, null);
        receiver.ConstraintsList.AddRange([new TypeConstraint(owner), new TypeConstraint(other)]);
        var completed = new List<AbstractType>();

        var slots = TypeSlots.Through(receiver, null, completed.Add);
        Assert.Empty(completed);
        Assert.Same(slot, slots.First().Slot);
        Assert.Same(owner, Assert.Single(completed));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void SubstitutionRequiresTheDeclaredSlotEvenWhenAnotherConstraintHasTheSameName(bool intern)
    {
        var interner = intern ? new HandBuiltModel().Interner : null;
        var original = new TypeParameter("T", 0, owner.Scope, null);
        var next = new TypeParameter("U", 1, owner.Scope, null);
        var other = new AbstractType("IOther", "Probe", owner.Scope, null, null);
        other.TypeSlotsList.Add(new TypeSlot("Item", 0, other.Scope, other));
        next.ConstraintsList.Add(new TypeConstraint(other));
        var projection = TypeSlots.Reference(original, slot, owner, [], interner);
        var substitution = TypeSubstitution.ForParameters([original], [next]);

        Assert.Same(projection, substitution.Apply(projection, interner));

        var inherited = new AbstractType("IInherited", "Probe", owner.Scope, null, null);
        inherited.BaseAbstractTypes.Add(owner);
        next.ConstraintsList.Add(new TypeConstraint(inherited));
        var result = Assert.IsType<AssociatedType>(substitution.Apply(projection, interner));
        Assert.Same(next, result.Receiver);
        Assert.Same(slot, result.Slot);
        Assert.Same(owner, result.Closing);
        if(intern)
        {
            Assert.Same(result, TypeSlots.Reference(next, slot, owner, [], interner));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CloneCycleEndsBeforeBaseSearchAndBaseCycleEndsOnAMiss()
    {
        var host = HandBuiltModel.Class("Host");
        var source = HandBuiltModel.Class("Source");
        var parent = HandBuiltModel.Class("Parent", host);
        host.BaseType = parent;
        host.CloneSourceType = source;
        source.CloneSourceType = host;
        Assert.Null(TypeSlots.Filler(slot, host));

        var inherited = HandBuiltModel.Class("Item");
        parent.NestedTypes.Add(inherited);
        Assert.Same(inherited, TypeSlots.Filler(slot, host));
        var cloned = HandBuiltModel.Class("Item");
        source.NestedTypes.Add(cloned);
        Assert.Same(cloned, TypeSlots.Filler(slot, host));
        var direct = HandBuiltModel.Class("Item");
        host.NestedTypes.Add(direct);
        Assert.Same(direct, TypeSlots.Filler(slot, host));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void OptionalWrapsOnlyAPresentFiller(bool intern)
    {
        var built = new HandBuiltModel();
        var interner = intern ? built.Interner : null;
        var absent = built.Type(WellKnownTypes.Void.Name);
        var wrapper = new TypeSlot("Optional", 0, owner.Scope, owner) { Optional = new UnionType([slot, absent]) };
        var host = HandBuiltModel.Class("Host");
        Assert.Null(TypeSlots.Close(wrapper, host, [], interner));

        var item = HandBuiltModel.Class("Item");
        host.NestedTypes.Add(item);
        var result = Assert.IsType<UnionType>(TypeSlots.Close(wrapper, host, [], interner));
        Assert.Same(item, OptionalUnion.InnerType(result));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AppliedSlotClosesItsFirstAbstractBound(bool intern)
    {
        var built = new HandBuiltModel();
        var interner = intern ? built.Interner : null;
        var parameter = new TypeParameter("V", 0, slot.Scope, slot);
        slot.TypeParametersList.Add(parameter);
        var bound = new AbstractType("IBound<>", "Probe", owner.Scope, null, null);
        bound.TypeParametersList.Add(new TypeParameter("W", 0, bound.Scope, bound));
        slot.ConstraintsList.AddRange([new TypeConstraint(built.Type("String")),
            new TypeConstraint(new ConstructedType(bound, [parameter])), new TypeConstraint(owner)]);
        var argument = built.Type("Int32");
        var application = new ConstructedType(slot, [argument]);
        Assert.Null(TypeSlots.Bound(slot, interner));
        var closed = Assert.IsType<ConstructedType>(TypeSlots.Bound(application, interner));
        Assert.Same(bound, closed.Definition);
        Assert.Same(argument, Assert.Single(closed.TypeArguments));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedApplicationKeepsTheConstructedReceiver(bool intern)
    {
        var built = new HandBuiltModel();
        var interner = intern ? built.Interner : null;
        var argument = built.Type("Int32");
        slot.TypeParametersList.Add(new TypeParameter("V", 0, slot.Scope, slot));
        var host = HandBuiltModel.Class("Host<>");
        host.TypeParametersList.Add(new TypeParameter("T", 0, host.Scope, host));
        var nested = new ClassType("Item<>", "Probe", host.Scope, host, null);
        nested.TypeParametersList.Add(new TypeParameter("X", 0, nested.Scope, nested));
        host.NestedTypes.Add(nested);
        var receiver = new ConstructedType(host, [built.Type("String")]);
        var filled = Assert.IsType<ConstructedType>(TypeSlots.Close(slot, receiver, [argument], interner));
        Assert.Same(nested, filled.Definition);
        Assert.Same(receiver, filled.Enclosing);
        Assert.Same(argument, Assert.Single(filled.TypeArguments));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericCloneAliasExpandsWithBothReceiverAndUseSiteArguments(bool intern)
    {
        var built = new HandBuiltModel();
        var interner = intern ? built.Interner : null;
        slot.TypeParametersList.Add(new TypeParameter("V", 0, slot.Scope, slot));
        var host = HandBuiltModel.Class("Host<>");
        var outer = new TypeParameter("T", 0, host.Scope, host);
        host.TypeParametersList.Add(outer);
        var alias = new TypeAlias("Item<>", "Probe", host.Scope, host, null!);
        var inner = new TypeParameter("U", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(inner);
        var pair = HandBuiltModel.Class("Pair<,>");
        pair.TypeParametersList.AddRange([new TypeParameter("A", 0, pair.Scope, pair), new TypeParameter("B", 1, pair.Scope, pair)]);
        alias.AliasedType = new ConstructedType(pair, [outer, inner]);
        host.NestedTypes.Add(alias);
        var clone = HandBuiltModel.Class("Clone");
        clone.CloneSourceType = new ConstructedType(host, [built.Type("String")]);

        Assert.Same(alias, TypeSlots.Filler(slot, clone));
        var result = Assert.IsType<ConstructedType>(TypeSlots.Close(slot, clone, [built.Type("Int32")], interner));
        Assert.Same(pair, result.Definition);
        Assert.Same(built.Type("String"), result.TypeArguments[0]);
        Assert.Same(built.Type("Int32"), result.TypeArguments[1]);
    }
}