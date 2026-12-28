using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model;

internal sealed class BindingRecords
{
    private readonly BindingRecords? parent;
    private readonly object? probeOwner;

    internal BindingRecords(TypeInterner interner)
    {
        Interner = interner;
    }

    internal BindingRecords(BindingRecords parent, object? probeOwner, bool isolateTypes)
    {
        this.parent = parent;
        this.probeOwner = probeOwner;
        Interner = isolateTypes ? parent.Interner.Isolated() : parent.Interner.Fork(Captures);
    }

    internal bool IsProbing(object owner)
    {
        return ReferenceEquals(probeOwner, owner) || parent?.IsProbing(owner) == true;
    }

    internal TypeInterner Interner { get; }

    internal List<SlotCapture> Captures { get; } = [];

    internal ConstraintClosureRegistry ConstructorConstraintClosures { get; } = new();

    internal VariadicUseRegistry VariadicUses { get; } = new();

    internal GenericCallRegistry GenericCalls { get; } = new();

    internal TaskDropRegistry TaskDrops { get; } = new();

    internal OptionalApplicationRegistry OptionalApplications { get; } = new();

    internal CompositeApplicationRegistry CompositeApplications { get; } = new();

    internal TypeNamingRegistry TypeNamings { get; } = new();

    internal void Absorb(BindingRecords child)
    {
        ConstructorConstraintClosures.Absorb(child.ConstructorConstraintClosures);
        VariadicUses.Absorb(child.VariadicUses);
        GenericCalls.Absorb(child.GenericCalls);
        TaskDrops.Absorb(child.TaskDrops);
        OptionalApplications.Absorb(child.OptionalApplications);
        CompositeApplications.Absorb(child.CompositeApplications);
        TypeNamings.Absorb(child.TypeNamings);
    }
}