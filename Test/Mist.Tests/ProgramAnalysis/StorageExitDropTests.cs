using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The drops the purity judge reads off a value, which must be the ones the backend runs: a completed value task's result
/// as well as its own, a task's own alone, the fields of an owned holder, none of an ordinary one, and a field of a type
/// parameter constrained owned.
/// </summary>
[Trait("Tier", "1")]
public sealed class StorageExitDropTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void AValueTaskDropsTheResultItCompletesAndATaskOnlyItself(bool valueTask, int drops)
    {
        var definition = ((ConstructedType)(valueTask ? f.ValueTask : f.Task)).Definition;
        var task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Token]);

        var found = PurityJudge.Drops(task, awaitable: true).ToList();

        Assert.Equal(drops, found.Count);
        Assert.Equal(valueTask, found.Exists(drop => ReferenceEquals(drop.Drop.DeclaringType, f.Token)));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AnOwnedHolderDropsItsFieldsAndAnOrdinaryOneNone(bool owned, int drops)
    {
        var holder = owned ? HandBuiltModel.OwnedClass("Bag") : HandBuiltModel.Class("Bag");
        holder.FieldsList.Add(new Field("Lamp", f.Plain, OwnershipKind.Unrestricted, default) { DeclaringType = holder });

        Assert.Equal(drops, PurityJudge.Drops(holder, awaitable: false).Count());
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, true)]
    [InlineData(TypeParameterConstraintKind.Class, false)]
    public void AFieldOfATypeParameterConstrainedOwnedIsDroppedWithItsHolder(TypeParameterConstraintKind constraint, bool dropped)
    {
        var holder = HandBuiltModel.OwnedClass("GH");
        var item = new TypeParameter("T", 0, new Scope(null), holder);
        item.ConstraintsList.Add(new KeywordConstraint(constraint));
        holder.TypeParametersList.Add(item);
        holder.FieldsList.Add(new Field("V", item, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        var closed = f.Model.Interner.GetOrCreateConstructedType(holder, [f.Plain]);

        Assert.Equal(dropped, PurityJudge.Drops(closed, awaitable: false).Any());
    }
}