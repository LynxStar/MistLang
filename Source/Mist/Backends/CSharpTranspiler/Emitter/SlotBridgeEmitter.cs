using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Reconciles a method, or a property read, whose type is a parameterized associated type slot with the
/// erased signature the emitted interface declares for it.
/// <para>
/// The implementor keeps returning its own nested type, because that is what the call site named and
/// what its members are reached through; the interface asks for the slot's bound, because
/// <see cref="SlotLift"/> has no higher-kinded parameter to lift the slot to. An EXPLICIT
/// implementation forwarding to the public member satisfies both, and only in return position --
/// widening a result is sound where narrowing an argument, a setter's value included, is not.
/// </para>
/// </summary>
internal static class SlotBridgeEmitter
{
    public static void Emit(
        ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        IReadOnlyList<IMistType>? reimplemented = null, IReadOnlyCollection<(Method Slot, string Signature)>? explicitDispatchers = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();

        foreach(var reached in SlotLift.Reached(type))
        {
            if(SlotLift.Definition(reached) is not AbstractType definition)
            {
                continue;
            }

            var substitution = TypeSubstitution.ForParameters(
                definition.TypeParametersList,
                reached is ConstructedType constructed ? constructed.TypeArguments : []);

            foreach(var method in definition.MethodsList)
            {
                if(method.Body is not null || !type.MethodsList.Any(own => own.Name == method.Name))
                {
                    continue;
                }

                ReportParameters(method, definition, diagnostics);

                if(SlotLift.Erased(method.ReturnType) is null || PackSlotBridgeEmitter.Arguments(method, substitution) is not null)
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);
                var source = ConformanceAnswers.Forwarded(method, substitution, fillers)?.Method;

                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                var name = $"{interfaceName}.{OverloadNames.Spelled(method)}";
                var (signature, arguments) = MethodEmitter.Forwarder(method, source, name, diagnostics, substitution);
                var target = OverloadNames.Spelled(source ?? method) + MethodEmitter.ForwardingTypeArguments(method, source);
                using var closed = TypeNameEmitter.Substituting(substitution);
                SlotBridgeBody.Emit(type, source, writer, signature, target, arguments, method);
            }

            foreach(var property in definition.PropertiesList)
            {
                EmitProperty(type, reached, definition, property, substitution, fillers, writer, diagnostics, ref anyEmitted);
            }
        }

        EmitFilledDefaults(type, reimplemented ?? [], explicitDispatchers ?? [], fillers, writer, diagnostics, ref anyEmitted);
    }

    /// <summary>
    /// C# reports a required slot whose return type nothing matches, but keeps the interface's default for one that has a
    /// body, so every abstract the type implements is searched here, a base class's that it implements again included. A
    /// slot that also takes an erased parameter keeps its default: no forwarder can narrow the argument.
    /// </summary>
    private static void EmitFilledDefaults(
        ConcreteType type, IReadOnlyList<IMistType> reimplemented, IReadOnlyCollection<(Method Slot, string Signature)> explicitDispatchers,
        IReadOnlyList<ConformanceAnalyzer.Filler> fillers, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var bridged = explicitDispatchers.Select(dispatch => dispatch.Signature).ToHashSet(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type).Concat(reimplemented), interner: null, type))
        {
            foreach(var slot in definition.MethodsList)
            {
                if(slot is not { Body: not null, Modifiers.IsStatic: false } || SlotLift.Erased(slot.ReturnType) is null
                    || slot.ParametersList.Exists(parameter => SlotLift.Erased(parameter.Type) is not null)
                    || AbstractDispatch.Dispatched(slot) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
                    || QualifiedAnswers.Method(type, reached, slot, substitution, interner: null) is not null
                    || ConformanceAnswers.Method(slot, substitution, fillers, mappings: null, interner: null, type) is not { Member: var source }
                    || ConformanceAnswers.Mapped(type, reached, slot, substitution, source, interner: null) is not null)
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
                {
                    using var copy = TypeEmitter.Copying(slot, source, arguments);
                    SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted);
                }
            }
        }
    }

    private static void EmitProperty(
        ConcreteType type, IMistType reached, AbstractType definition, Property property, TypeSubstitution substitution,
        IReadOnlyList<ConformanceAnalyzer.Filler> fillers, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        if(SlotLift.Erased(property.Type) is null || property.Modifiers.IsRef
            || QualifiedAnswers.Property(type, reached, property, substitution, interner: null) is not null
            || ConformanceAnswers.Property(property, substitution, fillers, mappings: null, interner: null) is not { } answer)
        {
            return;
        }

        using var closed = TypeNameEmitter.Substituting(substitution);
        var erased = TypeNameEmitter.Emit(property.Type);
        if(erased == Spelled(answer))
        {
            return;
        }

        if(property.Setter is not null)
        {
            ReportParameter("value", property.Type, property.Name, definition, diagnostics);
            return;
        }

        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        var name = $"{TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached)}.{IdentifierSpelling.Of(property.Name)}";
        writer.WriteLine($"{erased} {name} => this.{IdentifierSpelling.Of(answer.Member.Name)};");
    }

    private static string Spelled(ConformanceAnswers.PropertyAnswer answer)
    {
        using var inherited = TypeNameEmitter.Substituting(answer.Source);
        return TypeNameEmitter.Emit(answer.Member.Type);
    }

    private static void ReportParameters(Method method, AbstractType definition, DiagnosticBag diagnostics)
    {
        foreach(var parameter in method.ParametersList)
        {
            if(SlotLift.Erased(parameter.Type) is not null)
            {
                ReportParameter(parameter.Name, parameter.Type, method.Name, definition, diagnostics);
            }
        }
    }

    private static void ReportParameter(string parameter, IMistType type, string member, AbstractType definition, DiagnosticBag diagnostics)
    {
        if(definition.DeclarationNode is { } node)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.ParameterizedTypeSlotInParameter, node, null,
                new NameValue(parameter),
                DiagnosticSnapshot.Type(definition),
                new NameValue(member),
                DiagnosticSnapshot.Type(SlotLift.Definition(type)));
        }
    }
}