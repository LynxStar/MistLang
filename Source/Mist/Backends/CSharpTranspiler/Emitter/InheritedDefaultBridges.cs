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
                TypeEmitter.SeparateMember(writer, ref anyEmitted);

                switch(conformance.Mappings[slot])
                {
                    case MethodMapping method:
                        var signature = RelayVisibility(SignatureTypes(method.Target))
                            + MethodEmitter.EmitSignature(method.Target, diagnostics, relay);
                        var constraints = MethodEmitter.ConstraintLines(method.Target);
                        if(constraints.Count != 0)
                        {
                            signature += " " + string.Join(" ", constraints);
                        }

                        EmitMethod(type, method.Target, method.Source, signature, IdentifierSpelling.Of(method.SourceName), writer);
                        break;

                    case PropertyMapping property:
                        EmitProperty(property.Target, RelayVisibility([property.Target.Type]), relay, IdentifierSpelling.Of(property.SourceName), writer);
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
                    if(QualifiedAnswers.Method(baseType, closing, method, substitution, interner: null) is { } answer)
                    {
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        var signature = MethodEmitter.EmitSignature(method, diagnostics, $"{interfaceName}.{IdentifierSpelling.Of(method.Name)}");
                        EmitMethod(type, method, answer, signature, QualifiedCall.HiddenName(answer), writer);
                    }
                }

                foreach(var property in definition.PropertiesList)
                {
                    if(QualifiedAnswers.Property(baseType, closing, property, substitution, interner: null) is { } answer)
                    {
                        TypeEmitter.SeparateMember(writer, ref anyEmitted);
                        EmitProperty(property, "", $"{interfaceName}.{IdentifierSpelling.Of(property.Name)}", QualifiedCall.HiddenName(answer), writer);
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
                    var name = $"{interfaceName}.{IdentifierSpelling.Of(mapping.TargetName)}";
                    TypeEmitter.SeparateMember(writer, ref anyEmitted);

                    switch(mapping)
                    {
                        case MethodMapping method:
                            var signature = MethodEmitter.EmitSignature(method.Target, diagnostics, name);
                            EmitMethod(type, method.Target, source: null, signature, relay, writer);
                            break;

                        case PropertyMapping property:
                            EmitProperty(property.Target, "", name, relay, writer);
                            break;
                    }
                }
            }
        }
    }

    private static string RelayName(ConcreteType owner, int conformance, int mapping)
    {
        var identity = Convert.ToHexStringLower(Encoding.UTF8.GetBytes(owner.FullyQualifiedName));
        return $"__conformance_{identity}_{conformance}_{mapping}";
    }

    private static IEnumerable<IMistType> SignatureTypes(Method method)
    {
        var constraints = method.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList);
        return method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType)
            .Concat(constraints.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType))
            .Concat(constraints.OfType<ConstructorConstraint>().SelectMany(constraint => constraint.ParameterTypes));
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

    private static void EmitMethod(ConcreteType type, Method slot, Method? source, string signature, string target, CSharpWriter writer)
    {
        var typeArguments = MethodEmitter.ForwardingTypeArguments(slot, source);
        var arguments = MethodEmitter.ForwardingArguments(slot, source);
        var aliased = slot.Modifiers.IsRef ? "ref " : "";
        SlotBridgeBody.Emit(type, source, writer, signature, target + typeArguments, arguments, aliased);
    }

    private static void EmitProperty(Property slot, string modifiers, string name, string target, CSharpWriter writer)
    {
        var getter = slot.Getter is null ? "" : $"get => this.{target}; ";
        var setter = slot.Setter is null ? "" : $"set => this.{target} = value; ";
        writer.WriteLine($"{modifiers}{TypeNameEmitter.Emit(slot.Type)} {name} {{ {getter}{setter}}}");
    }
}