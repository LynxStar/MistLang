using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The parameterized constructor constraints an associated type slot puts on the type that fills it. No type argument is
/// written for a slot, so <see cref="ConstraintClosureRegistry"/> never sees these closings.
/// </summary>
internal static class SlotConstructorClosures
{
    public static IEnumerable<ConstraintClosure> Of(ProgramModel.Model.ProgramModel model)
    {
        return Fills(model).Where(fill => fill.Filler is not TypeParameter).SelectMany(fill => ConstraintClosureRegistry.Parameterized(fill.Slot)
            .Select(signature => new ConstraintClosure(
                fill.Filler, signature, [.. signature.Select(fill.Close)], [.. signature.Select(type => fill.Close(TypeSlots.Bound(type) ?? type))], fill.Node, [fill.Slot])));
    }

    public static IEnumerable<SlotFill> Fills(ProgramModel.Model.ProgramModel model)
    {
        var types = SourceTypes.Of(model).ToList();
        var constrained = types.OfType<AbstractType>()
            .SelectMany(type => type.TypeSlotsList)
            .Where(slot => !slot.HasInvalidConstraints && slot.ConstraintsList.Exists(constraint => constraint is ConstructorConstraint))
            .ToLookup(slot => slot.DeclaringType);

        return constrained.Count == 0 ? [] : types.OfType<ConcreteType>().SelectMany(type => Filled(type, constrained));
    }

    private static IEnumerable<SlotFill> Filled(ConcreteType conformer, ILookup<MistType?, TypeSlot> constrained)
    {
        if(conformer.DeclarationNode is not { } node)
        {
            yield break;
        }

        var listed = conformer is ClassType derived
            ? SlotLift.Reached(conformer).Concat(InheritedDefaultConformances.ReimplementedBy(derived)) : SlotLift.Reached(conformer);

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(listed, interner: null))
        {
            foreach(var slot in constrained[definition])
            {
                if(Closing(slot, conformer) is { } filler)
                {
                    yield return new SlotFill(slot, filler, filled, node);
                }
            }

            IMistType filled(IMistType type)
            {
                return TypeSlots.Applied(substitution.Apply(type, interner: null), closing, conformer);
            }
        }
    }

    private static IMistType? Closing(TypeSlot slot, ConcreteType conformer)
    {
        return TypeSlots.Filler(slot, conformer) switch
        {
            TypeAlias { AliasedType: { } aliased } alias => TypeSubstitution.ForParameters(alias.TypeParametersList, slot.TypeParametersList).Apply(aliased, interner: null),
            MemberType { TypeParametersList.Count: > 0 } nested when slot.TypeParametersList.Count > 0 => new ConstructedType(nested, slot.TypeParametersList),
            var filler => filler,
        };
    }
}

/// <param name="Close">Closes a type the slot's abstract writes on what the conformer closes and fills it with.</param>
internal sealed record SlotFill(TypeSlot Slot, IMistType Filler, Func<IMistType, IMistType> Close, SyntaxNode Node);