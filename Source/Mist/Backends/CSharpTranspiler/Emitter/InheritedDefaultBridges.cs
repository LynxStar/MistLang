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
    public static void EmitRelays(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        if(type.Modifiers.IsSealed || type.ConformancesList.Count == 0)
        {
            return;
        }

        var reached = new HashSet<string>(type.BaseAbstractTypes.Select(TypeNameEmitter.Emit), StringComparer.Ordinal);

        for(var index = 0; index < type.ConformancesList.Count; index++)
        {
            var conformance = type.ConformancesList[index];
            if(!reached.Add(TypeNameEmitter.Emit(conformance.AbstractType)))
            {
                continue;
            }

            for(var slot = 0; slot < conformance.Mappings.Count; slot++)
            {
                var relay = RelayName(type, index, slot);

                switch(conformance.Mappings[slot])
                {
                    case MethodMapping method:
                        foreach(var arguments in UnionSpecialization.CopiesOf(method.Target, method.Source))
                        {
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitMapping(type, method, arguments, UnionSpecialization.Copied(relay, arguments),
                                UnionSpecialization.Copied(method.SourceName, arguments), writer, diagnostics, isRelay: true);
                        }

                        break;

                    case PropertyMapping property:
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        EmitProperty(property.Target, RelayVisibility([property.Target.Type]), relay, IdentifierSpelling.Of(property.SourceName), writer, property.Source);
                        break;
                }
            }
        }
    }

    public static void EmitInherited(
        ClassType type, IReadOnlyList<IMistType> reimplemented, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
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
                    if(!AbstractDispatch.Dispatched(method) && QualifiedAnswers.Method(baseType, closing, method, substitution, interner: null) is { } answer)
                    {
                        foreach(var arguments in UnionSpecialization.CopiesOf(method, answer))
                        {
                            using var copy = TypeEmitter.Copying(method, answer, arguments);
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            var name = $"{interfaceName}.{UnionSpecialization.Copied(method.Name, arguments)}";
                            EmitMethod(type, method, answer, name, UnionSpecialization.Copied(QualifiedCall.HiddenName(answer), arguments), writer, diagnostics);
                        }
                    }
                }

                foreach(var property in definition.PropertiesList)
                {
                    if(!ClosingProperties.IsKeyed(property) && QualifiedAnswers.Property(baseType, closing, property, substitution, interner: null) is { } answer)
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
                            foreach(var arguments in UnionSpecialization.CopiesOf(method.Target, method.Source))
                            {
                                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                                EmitMapping(type, method, arguments, $"{interfaceName}.{UnionSpecialization.Copied(method.TargetName, arguments)}",
                                    UnionSpecialization.Copied(relay, arguments), writer, diagnostics, isRelay: false);
                            }

                            break;

                        case PropertyMapping property when !ClosingProperties.IsKeyed(property.Target):
                            TypeEmitter.SeparateMember(writer, ref anyEmitted);
                            EmitProperty(property.Target, "", $"{interfaceName}.{IdentifierSpelling.Of(property.TargetName)}", relay, writer);
                            break;
                    }
                }
            }
        }
    }

    private static string RelayName(ConcreteType owner, int conformance, int mapping)
    {
        var identity = Convert.ToHexStringLower(Encoding.UTF8.GetBytes(owner.FullyQualifiedName));
        return IdentifierSpelling.Generated("__conformance", $"{identity}_{conformance}_{mapping}");
    }

    private static string RelayVisibility(IEnumerable<IMistType> signature)
    {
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
        using var copy = TypeEmitter.Copying(mapping.Target, mapping.Source, arguments);
        var (slot, substitution) = MethodEmitter.Contract(mapping.Target, mapping.Declarer);
        using var closed = substitution is null ? null : TypeNameEmitter.Substituting(substitution);
        EmitMethod(type, slot, isRelay ? mapping.Source : null, name, target, writer, diagnostics, isRelay,
            isRelay ? mapping.Dispatch : null);
    }

    private static void EmitMethod(ConcreteType type, Method slot, Method? source, string name, string target,
        CSharpWriter writer, DiagnosticBag diagnostics, bool isRelay = false, MappedMethodDispatch? dispatch = null)
    {
        var typeArguments = MethodEmitter.ForwardingTypeArguments(slot, source);
        var visibility = isRelay ? RelayVisibility(MethodEmitter.SignatureTypes(slot)) : "";
        var constraints = isRelay ? MethodEmitter.ConstraintLines(slot) : [];
        var suffix = constraints.Count == 0 ? "" : " " + string.Join(" ", constraints);
        var (signature, arguments) = MethodEmitter.Forwarder(slot, source, name, diagnostics);
        SlotBridgeBody.EmitMapped(type, source, slot, writer, visibility + signature + suffix, target + typeArguments,
            arguments, dispatch);
    }

    private static void EmitProperty(Property slot, string modifiers, string name, string target, CSharpWriter writer, Property? source = null)
    {
        var getter = slot.Getter is null ? "" : ConstructionLowering.ForwardGetter(slot, source ?? slot, $"this.{target}") + " ";
        var setter = slot.Setter is null ? "" : ConstructionLowering.ForwardSetter(slot, source ?? slot, $"this.{target}") + " ";
        writer.WriteLine($"{modifiers}{TypeNameEmitter.Emit(slot.Type)} {name} {{ {getter}{setter}}}");
    }
}