using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model;

internal sealed class BindingRecords(TypeInterner interner)
{
    internal TypeInterner Interner { get; } = interner;

    internal object? ProbeOwner { get; init; }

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