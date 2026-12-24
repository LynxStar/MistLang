using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An abstract keeps no fields, so a default that builds the abstract's own type parameter or slot through a factory
/// (<see cref="ClosingWitnesses.IsAnsweredByConformers"/>) reads it from a member of the interface, which
/// every conformer answers with the constructor its closing chose.
/// </summary>
internal static class AbstractFactoryEmitter
{
    public static void Emit(MemberType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(type is AbstractType declaration)
        {
            foreach(var factory in Factories(declaration))
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"{ConstructorWitnesses.Parameter(factory)} {{ get; }}");
            }
        }
        else if(type is ConcreteType conformer)
        {
            var answered = new HashSet<string>(StringComparer.Ordinal);
            foreach(var (closing, definition, _) in AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null))
            {
                var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, conformer) ?? closing);
                foreach(var factory in InheritedAbstracts.Holds(conformer, closing) ? Factories(definition) : [])
                {
                    var name = $"{spelled}.{ConstructorWitnesses.Name(factory)}";
                    if(answered.Add(name))
                    {
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        var (delegated, value) = factory.Parameter is TypeSlot or AssociatedType ? ConstructorWitnesses.Answer(factory, closing, conformer)
                            : (ConstructorWitnesses.ArgumentType(factory, closing), ConstructorWitnesses.Arguments([factory], closing)[0]);
                        writer.WriteLine($"{delegated} {name} => {value};");
                    }
                }
            }
        }
    }

    internal static IEnumerable<ConstructorFactoryWitness> Factories(AbstractType definition)
    {
        return ConstructorWitnesses.Of([.. definition.TypeParametersList, .. definition.TypeSlotsList.Where(slot => slot.TypeParametersList.Count == 0)]).Where(factory => ClosingWitnesses.IsAnsweredByConformers(factory.Parameter));
    }
}