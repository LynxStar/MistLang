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

        var own = type.ConformancesList.Where(conformance => reached.Add(TypeNameEmitter.Emit(conformance.AbstractType))).SelectMany(conformance => conformance.Mappings);

        foreach(var mapping in own.Concat(AbsorbedAbstracts.InheritedMappings(type)))
        {
            if((mapping is MethodMapping dispatched && AbstractDispatch.Dispatches(type, dispatched))
                || (mapping is PropertyMapping keyed && ClosingProperties.IsKeyed(keyed.Target)))
            {
                continue;
            }

            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(mapping.Declarer, type) ?? mapping.Declarer);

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
                    EmitProperty(type, property, interfaceName, writer, diagnostics);
                    break;
            }
        }
    }

    private static void EmitMethod(
        ConcreteType type, MethodMapping mapping, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = mapping.Target;
        if(AsyncLentLocations.RefusesSlot(slot, mapping.Source, diagnostics) || SlotBridgeEmitter.RefusesNarrowed(type, mapping, diagnostics))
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

    private static void EmitProperty(
        ConcreteType type, PropertyMapping mapping, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = mapping.Target;
        if(SlotBridgeEmitter.RefusesNarrowed(type, mapping, diagnostics))
        {
            return;
        }

        var accessors = new List<string>(2);

        if(slot.Getter is not null)
        {
            accessors.Add(ConstructionLowering.ForwardGetter(slot, mapping.Source, $"this.{IdentifierSpelling.Of(mapping.Source.Name)}"));
        }

        if(slot.Setter is not null)
        {
            accessors.Add(ConstructionLowering.ForwardSetter(slot, mapping.Source, $"this.{IdentifierSpelling.Of(mapping.Source.Name)}"));
        }

        using var closed = SlotLift.BoundClosing(slot.Type, mapping.Declarer) is { } bound ? TypeNameEmitter.Substituting(bound) : null;
        writer.WriteLine(
            $"{TypeNameEmitter.Emit(slot.Type)} {interfaceName}.{IdentifierSpelling.Of(slot.Name)}"
            + $" {{ {string.Join(" ", accessors)} }}");
    }
}