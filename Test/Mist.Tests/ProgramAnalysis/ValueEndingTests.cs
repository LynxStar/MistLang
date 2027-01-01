using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ValueEndingTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AffineValuesHaveAnOwnerButNoRequiredRelease()
    {
        Assert.True(ValueEndings.IsOwned(f.Once, new([])));
        Assert.False(ValueEndings.OwesRelease(f.Once));
        Assert.False(ValueEndings.IsRelevant(f.Token));
        Assert.True(ValueEndings.IsRelevant(f.Shared));
        Assert.True(ValueEndings.OwesRelease(f.Shared));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalOnlyOwesItsPresentPayload()
    {
        var optional = f.Optional(f.Token);
        Assert.True(ValueEndings.IsOwned(optional, new([])));
        Assert.False(ValueEndings.IsOwned(f.Optional(f.Once), new([])));
        Assert.Same(f.Token, Assert.IsType<ValueEnding.Present>(ValueEndings.Action(optional, null)).Payload);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClosedDropResultCanReturnToItsReceiverThroughATaskAndAnOptional()
    {
        var slot = f.Open();
        f.Holder.TypeParametersList.Add(slot);
        var drop = new Method("Drop", slot, [], default) { DeclaringType = f.Holder };
        f.Holder.MethodsList.Add(drop);
        var closed = f.Model.Interner.GetOrCreateConstructedType(f.Holder, [f.Token]);
        f.Token.MethodsList.Clear();
        var pending = f.TaskOf(f.Optional(closed));
        f.Token.MethodsList.Add(new Method("Drop", pending, [], default) { DeclaringType = f.Token });

        var call = Assert.IsType<ValueEnding.Call>(ValueEndings.Action(closed, _ => true));
        Assert.Same(drop, call.Drop);
        Assert.Same(f.Token, call.Result);
        Assert.True(call.EndResult);
        Assert.True(call.Recursive);
        Assert.True(Assert.IsType<ValueEnding.Await>(ValueEndings.Action(pending, null)).EndResult);
        Assert.False(Assert.IsType<ValueEnding.Await>(ValueEndings.Action(f.Task, null)).EndResult);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AChainEnteringAnotherTypesCycleIsNotItselfRecursive()
    {
        f.Token.MethodsList.Clear();
        f.Token.MethodsList.Add(new Method("Drop", f.Token, [], default) { DeclaringType = f.Token });
        f.Holder.MethodsList.Add(new Method("Drop", f.Token, [], default) { DeclaringType = f.Holder });

        Assert.False(Assert.IsType<ValueEnding.Call>(ValueEndings.Action(f.Holder, null)).Recursive);
        Assert.True(Assert.IsType<ValueEnding.Call>(ValueEndings.Action(f.Token, null)).Recursive);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ArrayCleanupEndsOnlyOccupiedElementsThroughTheOptionalAnswer()
    {
        var element = f.Optional(f.Token);
        var storage = new ConstructedType(f.Model.Type("Array<,>"), [element, UnknownType.Instance]);

        var answer = Assert.IsType<ValueEnding.Elements>(ValueEndings.Action(storage, null, new([])));

        Assert.Null(answer.Count);
        Assert.Same(element, answer.Element);
        Assert.Same(f.Token, Assert.IsType<ValueEnding.Present>(ValueEndings.Action(answer.Element, null)).Payload);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void SuppliedStorageEndsItsClosedElementsOnlyWhenCleanupIsRequired()
    {
        var list = new ClassType("List<>", "Standard", null, null, null) { StoredByTarget = true };
        var count = new Property("Count", f.Int32, default) { Getter = new() };
        list.PropertiesList.Add(count);
        var closed = new ConstructedType(list, [f.Token]);

        Assert.Null(ValueEndings.Action(closed, _ => false));
        var action = Assert.IsType<ValueEnding.Elements>(ValueEndings.Action(closed, _ => true));
        Assert.Same(count, action.Count);
        Assert.Same(f.Token, action.Element);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OwnershipKind.ReadonlyRef)]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void ALoanProjectionKeepsTheReleaseWithTheLender(OwnershipKind mode)
    {
        var list = new ClassType("List<>", "Standard", null, null, null) { StoredByTarget = true, ProjectionMode = mode };
        list.PropertiesList.Add(new Property("Count", f.Int32, default) { Getter = new() });

        Assert.Null(ValueEndings.Collection(new ConstructedType(list, [f.Token])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void RemovalByValueEndsTheItemAtTheFirstMatchingSlot()
    {
        var list = new ClassType("List<>", "Standard", null, null, null) { StoredByTarget = true };
        var search = new Method("IndexOf", f.Int32, [new Parameter("value", f.Shared)], default);
        var at = new Method("RemoveAt", f.Void, [new Parameter("index", f.Int32)], default);
        list.MethodsList.AddRange([search, at]);
        var remove = new Method("Remove", f.Boolean, search.ParametersList, default) { DeclaringType = list };

        var change = Assert.IsType<ElementChange.Remove>(ValueEndings.Change(remove, false));

        Assert.Same(search, change.Search);
        Assert.Same(at, change.At);
    }
}