using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class InheritedDefaultBridges
{
    private const string RelayPrefix = "__conformance";

    public static void EmitRelays(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, VariadicUseRegistry? uses = null)
    {
        foreach(var (relay, mapping) in Relays(type))
        {
            switch(mapping)
            {
                case MethodMapping method:
                    foreach(var width in TypeEmitter.RestatedWidths(method.Target, uses, type))
                    {
                        using var specialized = width?.Enter();
                        foreach(var arguments in UnionSpecialization.CopiesOf(method.DeclaredSlot, method.Source))
                        {
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitMapping(type, method, arguments, UnionSpecialization.Copied(relay, arguments),
                                arguments is null ? MappedDefaultCall.Name(type, method.Source) : UnionSpecialization.Copied(method.Source, method.SourceName, arguments), writer, diagnostics, isRelay: true);
                        }
                    }

                    break;

                case PropertyMapping property:
                    TypeEmitter.SeparateMember(writer, ref anyEmitted);
                    EmitProperty(property.Target, RelayVisibility(type, [property.Target.Type]), relay, IdentifierSpelling.Of(property.SourceName), writer, property.Source, property.Declarer);
                    break;
            }
        }
    }

    public static string? Relay(StructType type, MemberMapping? mapping)
    {
        return Relays(type).FirstOrDefault(each => ReferenceEquals(each.Mapping, mapping)).Relay;
    }

    public static bool IsRelay(string name)
    {
        return name.StartsWith(IdentifierSpelling.Generated(RelayPrefix, ""), StringComparison.Ordinal);
    }

    private static IEnumerable<(string Relay, MemberMapping Mapping)> Relays(ConcreteType type)
    {
        var owners = type is StructType { BaseType: not null } ? ConformanceAnalyzer.ReceiverChain(type).Select(link => link.Type).ToList() : [type];
        if(type is ClassType { Modifiers.IsSealed: true } || owners.TrueForAll(owner => owner.ConformancesList.Count == 0))
        {
            yield break;
        }

        var reached = new HashSet<string>(type.BaseAbstractTypes.Select(closing => closing.FullyQualifiedName), StringComparer.Ordinal);
        var restated = type is StructType
            ? AbstractInheritance.Reached(AbsorbedAbstracts.WithWithheld(type), interner: null).Select(entry => entry.Type).ToList() : null;
        var inherited = AbsorbedAbstracts.InheritedMappings(type);

        foreach(var owner in owners)
        {
            for(var index = 0; index < owner.ConformancesList.Count; index++)
            {
                var conformance = owner.ConformancesList[index];
                if(!reached.Add(conformance.AbstractType.FullyQualifiedName) && ReferenceEquals(owner, type))
                {
                    continue;
                }

                for(var slot = 0; slot < conformance.Mappings.Count; slot++)
                {
                    var mapping = conformance.Mappings[slot];
                    if((restated is null || (mapping is MethodMapping && restated.Exists(closing => ContextKeys.Same(closing, mapping.Declarer))))
                        && (ReferenceEquals(owner, type) || inherited.Contains(mapping)))
                    {
                        yield return (RelayName(owner, index, slot), mapping);
                    }
                }
            }
        }
    }

    public static void EmitInherited(
        ClassType type, IReadOnlyList<IMistType> reimplemented, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        VariadicUseRegistry? uses = null)
    {
        if(reimplemented.Count == 0 || type.BaseType is not { } baseType)
        {
            return;
        }

        var affected = AbstractInheritance.Reached(reimplemented, interner: null).Select(entry => entry.Type).ToList();
        var listed = AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).Select(entry => entry.Type).ToList();
        var ancestors = ConformanceAnalyzer.ReceiverChain(baseType).ToList();

        foreach(var (closing, definition, substitution, conformance) in QualifiedAnswers.Reached(baseType))
        {
            if(!affected.Exists(each => ContextKeys.Same(each, closing)) || listed.Exists(each => ContextKeys.Same(each, closing)))
            {
                continue;
            }

            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);

            // Reimplementing an interface also remaps its other slots, including inherited explicit answers.
            using(TypeNameEmitter.Substituting(substitution))
            {
                foreach(var method in definition.MethodsList)
                {
                    if(!AbstractDispatch.Dispatched(method) && QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, baseType, closing, method, substitution, interner: null) is { } answer)
                    {
                        foreach(var width in TypeEmitter.RestatedWidths(method, uses, type))
                        {
                            using var specialized = width?.Enter();
                            foreach(var arguments in UnionSpecialization.CopiesOf(method, answer))
                            {
                                using var copy = TypeEmitter.Copying(method, answer, arguments);
                                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                                var name = $"{interfaceName}.{TypeEmitter.AtWidths(method, UnionSpecialization.Copied(method, method.Name, arguments))}";
                                EmitMethod(type, method, answer, name, TypeEmitter.AtWidths(method, UnionSpecialization.Copied(QualifiedCall.HiddenName(answer), arguments)), writer, diagnostics,
                                    unpacked: PackSlotBridgeEmitter.Arguments(method, substitution, answer));
                            }
                        }
                    }
                }

                foreach(var property in definition.PropertiesList)
                {
                    if(!ClosingProperties.IsKeyed(property) && QualifiedAnswers.Property(EmissionFlow.Graphs.Clones, baseType, closing, property, substitution, interner: null) is { } answer)
                    {
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        EmitProperty(property, "", $"{interfaceName}.{IdentifierSpelling.Of(property.Name)}", QualifiedCall.HiddenName(answer), writer, answer);
                    }
                }
            }

            if(conformance is not null)
            {
                var owner = ancestors.First(link => link.Type.ConformancesList.Contains(conformance));
                var index = owner.Type.ConformancesList.IndexOf(conformance);
                using var closingOwner = TypeNameEmitter.Substituting(owner.Substitution);

                for(var slot = 0; slot < conformance.Mappings.Count; slot++)
                {
                    var mapping = conformance.Mappings[slot];
                    if(!ContextKeys.Same(owner.Substitution.Apply(mapping.Declarer, interner: null), closing))
                    {
                        continue;
                    }

                    var relay = RelayName(owner.Type, index, slot);
                    switch(mapping)
                    {
                        case MethodMapping method:
                            EmitMapped(type, method, interfaceName, relay, writer, diagnostics, ref anyEmitted, uses);
                            break;

                        case PropertyMapping property when !ClosingProperties.IsKeyed(property.Target):
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitProperty(property.Target, "", $"{interfaceName}.{IdentifierSpelling.Of(property.TargetName)}", relay, writer, declarer: closing);
                            break;
                    }
                }
            }
        }
    }

    public static void EmitInheritedMapping(
        ClassType type, MethodMapping mapping, string interfaceName, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        VariadicUseRegistry? uses = null)
    {
        foreach(var (owner, _, substitution) in ConformanceAnalyzer.ReceiverChain(type).Skip(1))
        {
            var index = owner.ConformancesList.FindIndex(conformance => conformance.Mappings.Contains(mapping));
            if(index >= 0)
            {
                using var closed = TypeNameEmitter.Substituting(substitution);
                EmitMapped(type, mapping, interfaceName, RelayName(owner, index, owner.ConformancesList[index].Mappings.ToList().IndexOf(mapping)),
                    writer, diagnostics, ref anyEmitted, uses);
                return;
            }
        }
    }

    private static void EmitMapped(
        ClassType type, MethodMapping mapping, string interfaceName, string relay, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        VariadicUseRegistry? uses)
    {
        if(!ConformanceEmitter.IsDeclared(mapping))
        {
            return;
        }

        foreach(var width in TypeEmitter.RestatedWidths(mapping.Target, uses, type))
        {
            using var specialized = width?.Enter();
            foreach(var arguments in UnionSpecialization.CopiesOf(mapping.DeclaredSlot, mapping.Source))
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                var target = arguments is null ? ConformanceEmitter.SlotName(mapping) : UnionSpecialization.Copied(mapping.DeclaredSlot, mapping.TargetName, arguments);
                EmitMapping(type, mapping, arguments, $"{interfaceName}.{TypeEmitter.AtWidths(mapping.Target, target)}",
                    UnionSpecialization.Copied(relay, arguments), writer, diagnostics, isRelay: false);
            }
        }
    }

    private static string RelayName(ConcreteType owner, int conformance, int mapping)
    {
        var identity = Convert.ToHexStringLower(Encoding.UTF8.GetBytes(owner.FullyQualifiedName));
        return IdentifierSpelling.Generated(RelayPrefix, $"{identity}_{conformance}_{mapping}");
    }

    private static string RelayVisibility(ConcreteType type, Method slot)
    {
        if(type is StructType || UnionSpecialization.CopyOf(slot) is null)
        {
            return RelayVisibility(type, MethodEmitter.SignatureTypes(slot));
        }

        return MethodEmitter.CopyAccess(slot, type) == Accessibility.Public ? "protected " : "private protected ";
    }

    private static string RelayVisibility(ConcreteType type, IEnumerable<IMistType> signature)
    {
        if(type is StructType)
        {
            return "private ";
        }

        var visibility = signature.Select(TypeNameEmitter.Closed).Select(Declarations.Effective).ToList();
        if(visibility.Contains(Accessibility.Private))
        {
            return "private ";
        }

        return visibility.Contains(Accessibility.Internal) ? "private protected " : "protected ";
    }

    private static void EmitMapping(ConcreteType type, MethodMapping mapping, IReadOnlyList<IMistType>? arguments, string name, string target,
        CSharpWriter writer, DiagnosticBag diagnostics, bool isRelay)
    {
        var (slot, substitution) = MethodEmitter.Contract(mapping.Target, mapping.Declarer);
        using var copy = TypeEmitter.Copying(slot, mapping.Source, arguments);
        using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution);
        EmitMethod(type, slot, isRelay ? mapping.Source : null, name, isRelay ? TypeEmitter.AtWidths(mapping.Target, target) : target, writer, diagnostics, isRelay,
            isRelay ? mapping.Dispatch : null,
            isRelay && substitution is not null ? PackSlotBridgeEmitter.Arguments(slot, substitution, mapping.Source) : null);
    }

    private static void EmitMethod(ConcreteType type, Method slot, Method? source, string name, string target,
        CSharpWriter writer, DiagnosticBag diagnostics, bool isRelay = false, MappedMethodDispatch? dispatch = null, string? unpacked = null)
    {
        var typeArguments = MethodEmitter.ForwardingTypeArguments(slot, source);
        var visibility = isRelay ? RelayVisibility(type, slot) : "";
        var constraints = isRelay ? MethodEmitter.ConstraintLines(slot) : [];
        var suffix = constraints.Count == 0 ? "" : " " + string.Join(" ", constraints);
        var (signature, arguments) = MethodEmitter.Forwarder(slot, source, name, diagnostics, unpacked: unpacked);
        SlotBridgeBody.EmitMapped(type, source, slot, writer, visibility + signature + suffix, target + typeArguments,
            arguments, dispatch);
    }

    private static void EmitProperty(Property slot, string modifiers, string name, string target, CSharpWriter writer, Property? source = null, IMistType? declarer = null)
    {
        var bound = declarer is null ? null : SlotLift.BoundClosing(slot.Type, declarer);
        using var closed = bound is null ? null : TypeNameEmitter.Substituting(bound);
        var getter = slot.Getter is null ? "" : ConstructionLowering.ForwardGetter(slot, source ?? slot, $"this.{target}") + " ";
        var setter = slot.Setter is null ? "" : ConstructionLowering.ForwardSetter(slot, source ?? slot, $"this.{target}") + " ";
        var type = (declarer is null ? null : TupleNameBridgeEmitter.QualifiedType(slot, declarer)) ?? TypeNameEmitter.Emit(slot.Type);
        writer.WriteLine($"{modifiers}{type} {name} {{ {getter}{setter}}}");
    }
}