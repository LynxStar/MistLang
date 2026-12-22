using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// EXPLICIT rather than public: a mapping may carry the slot's own name, where a public forwarder
/// would redeclare the member it forwards to. Why the Mist-visible and C#-visible member sets have to
/// agree is at <see cref="ConcreteType.ConformancesList"/>.
/// </summary>
internal static class ConformanceEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var reached = new HashSet<string>(type.BaseAbstractTypes.Select(TypeNameEmitter.Emit), StringComparer.Ordinal);

        foreach(var conformance in type.ConformancesList)
        {
            if(!reached.Add(TypeNameEmitter.Emit(conformance.AbstractType)))
            {
                continue;
            }

            foreach(var mapping in conformance.Mappings)
            {
                if((mapping is MethodMapping dispatched && AbstractDispatch.Dispatches(type, dispatched))
                    || (mapping is PropertyMapping keyed && ClosingProperties.IsKeyed(keyed.Target)))
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(mapping.Declarer);

                switch(mapping)
                {
                    case MethodMapping method:
                        foreach(var arguments in UnionSpecialization.CopiesOf(method.Target, method.Source))
                        {
                            using var copy = TypeEmitter.Copying(method.Target, method.Source, arguments);
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitMethod(type, method, interfaceName, writer, diagnostics);
                        }

                        break;

                    case PropertyMapping property:
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        EmitProperty(property, interfaceName, writer);
                        break;
                }
            }
        }
    }

    private static void EmitMethod(
        ConcreteType type, MethodMapping mapping, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = mapping.Target;
        if(AsyncLentLocations.RefusesSlot(slot, mapping.Source, diagnostics))
        {
            return;
        }

        var typeParams = MethodEmitter.ForwardingTypeArguments(slot, mapping.Source);
        var name = $"{interfaceName}.{OverloadNames.Spelled(slot)}";
        var (contract, substitution) = MethodEmitter.Contract(slot, mapping.Declarer);
        var (signature, arguments) = MethodEmitter.Forwarder(contract, mapping.Source, name, diagnostics, substitution);
        using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution);
        SlotBridgeBody.EmitMapped(type, mapping.Source, contract, writer, signature,
            $"{OverloadNames.Spelled(mapping.Source)}{typeParams}", arguments, mapping.Dispatch);
    }

    private static void EmitProperty(PropertyMapping mapping, string interfaceName, CSharpWriter writer)
    {
        var slot = mapping.Target;
        var accessors = new List<string>(2);

        if(slot.Getter is not null)
        {
            accessors.Add(ConstructionLowering.ForwardGetter(slot, mapping.Source, $"this.{IdentifierSpelling.Of(mapping.Source.Name)}"));
        }

        if(slot.Setter is not null)
        {
            accessors.Add(ConstructionLowering.ForwardSetter(slot, mapping.Source, $"this.{IdentifierSpelling.Of(mapping.Source.Name)}"));
        }

        writer.WriteLine(
            $"{TypeNameEmitter.Emit(slot.Type)} {interfaceName}.{IdentifierSpelling.Of(slot.Name)}"
            + $" {{ {string.Join(" ", accessors)} }}");
    }
}