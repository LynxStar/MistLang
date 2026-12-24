using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, VariadicUseRegistry? uses = null)
    {
        foreach(var mapping in Written(type))
        {
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(mapping.Declarer, type) ?? mapping.Declarer);

            switch(mapping)
            {
                case MethodMapping method:
                    foreach(var width in TypeEmitter.RestatedWidths(method.Target, uses, type))
                    {
                        using var specialized = width?.Enter();
                        foreach(var arguments in UnionSpecialization.CopiesOf(method.DeclaredSlot, method.Source))
                        {
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitMethod(type, method, arguments, interfaceName, writer, diagnostics);
                        }
                    }

                    break;

                case PropertyMapping property:
                    TypeEmitter.SeparateMember(writer, ref anyEmitted);
                    EmitProperty(type, property, interfaceName, writer, diagnostics);
                    break;
            }
        }
    }

    /// <summary>The mappings the type answers with an explicit member of its own, rather than through a dispatcher.</summary>
    public static IEnumerable<MemberMapping> Written(ConcreteType type)
    {
        var reached = new HashSet<string>(type.BaseAbstractTypes.Select(TypeNameEmitter.Emit), StringComparer.Ordinal);
        return type.ConformancesList.Where(conformance => reached.Add(TypeNameEmitter.Emit(conformance.AbstractType))).SelectMany(conformance => conformance.Mappings)
            .Concat(AbsorbedAbstracts.InheritedMappings(type))
            .Where(mapping => mapping is MethodMapping method ? !AbstractDispatch.Dispatches(type, method) && IsDeclared(method)
                : mapping is not PropertyMapping property || !ClosingProperties.IsKeyed(property.Target));
    }

    private static void EmitMethod(
        ConcreteType type, MethodMapping mapping, IReadOnlyList<IMistType>? copied, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slot = mapping.Target;
        if(AsyncLentLocations.RefusesSlot(slot, mapping.Source, diagnostics) || SlotBridgeEmitter.RefusesNarrowed(type, mapping, diagnostics))
        {
            return;
        }

        var (contract, substitution) = MethodEmitter.Contract(slot, mapping.Declarer);
        using var copy = TypeEmitter.Copying(contract, mapping.Source, copied);
        var typeParams = MethodEmitter.ForwardingTypeArguments(contract, mapping.Source);
        var name = $"{interfaceName}.{TypeEmitter.AtWidths(slot, copied is null ? SlotName(mapping) : OverloadNames.Spelled(contract))}";
        var (signature, arguments) = MethodEmitter.Forwarder(contract, mapping.Source, name, diagnostics, substitution);
        using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution);
        if(RefStructDefaults.BoxedBy(mapping.Source.DefaultDeclaration ?? mapping.Source, type, mapping.Source.DefaultClosing) is not null)
        {
            writer.WriteLine($"{signature} => throw new {TypeNames.Of("System.Diagnostics.UnreachableException")}();");
            return;
        }

        SlotBridgeBody.EmitMapped(type, mapping.Source, contract, writer, signature,
            $"{TypeEmitter.AtWidths(slot, MappedDefaultCall.Name(type, mapping.Source))}{typeParams}", arguments, mapping.Dispatch);
    }

    internal static bool IsDeclared(MethodMapping mapping)
    {
        return mapping.Target.EnclosingConditions.Count == 0 || Specialized(mapping.Declarer) is not { } closing
            || OverloadResolution.AdmitsConstraintOverload(mapping.Target, TypeSubstitution.ForReceiver(closing), new());
    }

    internal static string SlotName(MethodMapping mapping)
    {
        var slot = mapping.Target;
        var declared = slot is { DeclarationNode: { } node, DeclaringType: { } owner }
            ? owner.MethodsList.Find(method => ReferenceEquals(method.DeclarationNode, node)) ?? slot : slot;

        return UnionSpecialization.CopyOf(slot) is null && Specialized(mapping.Declarer) is { } closing
            && UnionSpecialization.CollidingName(declared, closing) is { } renamed ? renamed : OverloadNames.Spelled(slot);
    }

    private static ConstructedType? Specialized(IMistType declarer)
    {
        return TypeNameEmitter.Closed(declarer) is ConstructedType closing && UnionSpecialization.NameOf(closing) is not null ? closing : null;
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
            $"{TupleNameBridgeEmitter.QualifiedType(slot, mapping.Declarer) ?? TypeNameEmitter.Emit(slot.Type)} {interfaceName}.{IdentifierSpelling.Of(slot.Name)}"
            + $" {{ {string.Join(" ", accessors)} }}");
    }
}