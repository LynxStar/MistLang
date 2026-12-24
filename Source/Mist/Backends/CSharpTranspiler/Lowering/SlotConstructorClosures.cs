using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The parameterized constructor constraints an associated type slot puts on the type that fills it, and those the filler's
/// own type arguments answer. No type argument is written for a slot, and the target of an alias is bound before any
/// constraint is, so <see cref="ConstraintClosureRegistry"/> never sees these closings.
/// </summary>
internal static class SlotConstructorClosures
{
    public static IEnumerable<ConstraintClosure> Of(ProgramModel.Model.ProgramModel model)
    {
        var types = SourceTypes.Of(model).ToList();
        var slots = types.OfType<AbstractType>()
            .SelectMany(type => type.TypeSlotsList)
            .Where(slot => !slot.HasInvalidConstraints)
            .ToLookup(slot => slot.DeclaringType);

        return slots.Count == 0 ? [] : types.OfType<ConcreteType>().SelectMany(type => Filled(type, slots));
    }

    private static IEnumerable<ConstraintClosure> Filled(ConcreteType conformer, ILookup<MistType?, TypeSlot> slots)
    {
        if(conformer.DeclarationNode is not { } node)
        {
            yield break;
        }

        var listed = conformer is ClassType derived
            ? SlotLift.Reached(conformer).Concat(InheritedDefaultConformances.ReimplementedBy(derived)) : SlotLift.Reached(conformer);

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(listed, interner: null))
        {
            foreach(var slot in slots[definition])
            {
                if(Closing(slot, conformer) is not { } filler || filler is TypeParameter)
                {
                    continue;
                }

                foreach(var named in ConstraintClosureRegistry.TargetClosures(filler, node))
                {
                    if(slot.TypeParametersList.Count == 0 || SlotLift.Definition(named.TypeArgument) is MemberType { Assembly.HasMistSource: true })
                    {
                        yield return named;
                    }
                }

                foreach(var signature in ConstraintClosureRegistry.Parameterized(slot))
                {
                    yield return new ConstraintClosure(
                        filler, signature, [.. signature.Select(filled)], [.. signature.Select(type => filled(TypeSlots.Bound(type) ?? type))], node);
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