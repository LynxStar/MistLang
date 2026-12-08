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
                TypeEmitter.SeparateMember(writer, ref anyEmitted);

                var interfaceName = TypeNameEmitter.Emit(mapping.Declarer);

                switch(mapping)
                {
                    case MethodMapping method:
                        EmitMethod(method, interfaceName, writer, diagnostics);
                        break;

                    case PropertyMapping property:
                        EmitProperty(property, interfaceName, writer);
                        break;
                }
            }
        }
    }

    private static void EmitMethod(
        MethodMapping mapping, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = mapping.Target;
        if(AsyncLentLocations.RefusesSlot(slot, mapping.Source, diagnostics))
        {
            return;
        }

        var signature = MethodEmitter.EmitSignature(slot, diagnostics, $"{interfaceName}.{IdentifierSpelling.Of(slot.Name)}");
        if(AsyncStructReceiver.NeedsCell(mapping.Source))
        {
            AsyncSlotDispatch.EmitBridge(signature, writer);
            return;
        }

        var typeParams = MethodEmitter.ForwardingTypeArguments(slot, mapping.Source);
        var arguments = MethodEmitter.ForwardingArguments(slot, mapping.Source);
        var aliased = slot.Modifiers.IsRef ? "ref " : "";
        var completion = AsyncPromotion.IsPromoted(mapping.Source) ? ".GetAwaiter().GetResult()" : "";

        writer.WriteLine(
            signature
            + $" => {aliased}this.{IdentifierSpelling.Of(mapping.Source.Name)}{typeParams}({arguments}){completion};");
    }

    private static void EmitProperty(PropertyMapping mapping, string interfaceName, CSharpWriter writer)
    {
        var slot = mapping.Target;
        var accessors = new List<string>(2);

        if(slot.Getter is not null)
        {
            accessors.Add($"get => this.{IdentifierSpelling.Of(mapping.Source.Name)};");
        }

        if(slot.Setter is not null)
        {
            accessors.Add($"set => this.{IdentifierSpelling.Of(mapping.Source.Name)} = value;");
        }

        writer.WriteLine(
            $"{TypeNameEmitter.Emit(slot.Type)} {interfaceName}.{IdentifierSpelling.Of(slot.Name)}"
            + $" {{ {string.Join(" ", accessors)} }}");
    }
}