using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An abstract keeps no fields, so a default that builds the abstract's own type parameter through a factory
/// (<see cref="ConstructorConstraintInterfaces.IsConfined(TypeParameter)"/>) reads it from a member of the interface, which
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
                        writer.WriteLine($"{ConstructorWitnesses.ArgumentType(factory, closing)} {name} => {ConstructorWitnesses.Arguments([factory], closing)[0]};");
                    }
                }
            }
        }
    }

    private static IEnumerable<ConstructorFactoryWitness> Factories(AbstractType definition)
    {
        return ConstructorWitnesses.Of(definition.TypeParametersList).Where(factory => ConstructorConstraintInterfaces.IsConfined(factory.Parameter));
    }
}