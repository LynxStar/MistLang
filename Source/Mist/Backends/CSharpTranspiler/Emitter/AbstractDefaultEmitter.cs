using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An abstract keeps no fields, so a default body that reads the default of the abstract's own type parameter or slot
/// reads it from a member of the interface, which every conformer answers from its closing. Only a parameter some
/// body reads has one, so an abstract whose bodies read none asks nothing of its conformers.
/// </summary>
internal static class AbstractDefaultEmitter
{
    public static void Emit(MemberType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(type is AbstractType declaration)
        {
            foreach(var parameter in Read(declaration))
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"{DefaultConstraintWitness.Parameter(parameter)} {{ get; }}");
            }
        }
        else if(type is ConcreteType conformer)
        {
            EmitAnswers(conformer, writer, ref anyEmitted);
        }
    }

    public static IEnumerable<TypeParameter> Constrained(AbstractType definition)
    {
        return definition.MethodsList.Exists(method => method is { Body: not null, Modifiers.IsStatic: false })
            ? (UnionSpecialization.Specializes(definition) ? [] : definition.TypeParametersList)
                .Concat(definition.TypeSlotsList.Where(slot => slot.TypeParametersList.Count == 0)).Where(DefaultConstraintWitness.Constrains)
            : [];
    }

    private static void EmitAnswers(ConcreteType conformer, CSharpWriter writer, ref bool anyEmitted)
    {
        using var stored = DefaultWitnesses.UsingStored(conformer);
        var answered = new HashSet<string>(StringComparer.Ordinal);

        foreach(var (closing, definition, _) in AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null))
        {
            var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, conformer) ?? closing);

            foreach(var parameter in InheritedAbstracts.Holds(conformer, closing) ? Read(definition) : [])
            {
                var name = $"{spelled}.{DefaultConstraintWitness.Name(parameter)}";
                var product = Product(parameter, closing, conformer);

                if(answered.Add(name) && DefaultWitnesses.Handed(conformer, product) is { } value)
                {
                    TypeEmitter.SeparateMember(writer, ref anyEmitted);
                    writer.WriteLine($"{DefaultConstraintWitness.DelegateType(TypeNameEmitter.Closed(product))} {name} => {value};");
                }
            }
        }
    }

    public static IMistType Product(TypeParameter parameter, IMistType closing, ConcreteType conformer)
    {
        return TypeSlots.Applied(TypeSubstitution.ForReceiver(closing as ConstructedType).Apply(parameter, interner: null), closing, conformer);
    }

    private static List<TypeParameter> Read(AbstractType definition)
    {
        var constrained = Constrained(definition).ToList();

        if(constrained.Count == 0)
        {
            return constrained;
        }

        var read = BodyEmitter.DefaultsRead(definition);
        return constrained.FindAll(read.Contains);
    }
}