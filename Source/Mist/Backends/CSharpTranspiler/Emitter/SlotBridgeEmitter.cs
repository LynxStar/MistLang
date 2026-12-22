using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Reconciles a method, a property read or an indexer read whose type is a parameterized associated type slot,
/// or an optional of one, with the erased signature the emitted interface declares for it.
/// <para>
/// The implementor keeps returning its own nested type, because that is what the call site named and
/// what its members are reached through; the interface asks for the slot's bound, because
/// <see cref="SlotLift"/> has no higher-kinded parameter to lift the slot to. An EXPLICIT
/// implementation forwarding to the answering member satisfies both, and only in return position --
/// widening a result is sound where narrowing an argument, a setter's value included, is not.
/// </para>
/// </summary>
internal static class SlotBridgeEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        IReadOnlyCollection<(Method Slot, string Signature)>? explicitDispatchers = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = (explicitDispatchers ?? []).Select(dispatch => dispatch.Signature).ToHashSet(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type), interner: null, type))
        {
            var closing = new Closing(type, reached, definition, substitution, fillers, bridged);

            foreach(var slot in definition.MethodsList)
            {
                EmitMethod(closing, slot, writer, diagnostics, ref anyEmitted);
            }

            foreach(var slot in definition.PropertiesList)
            {
                EmitProperty(closing, slot, writer, diagnostics, ref anyEmitted);
            }

            foreach(var slot in definition.IndexersList)
            {
                EmitIndexer(closing, slot, writer, diagnostics, ref anyEmitted);
            }
        }
    }

    public static bool Implements(Method qualified)
    {
        return Contract(qualified.ImplementedClosing) is var (definition, substitution)
            && definition.MethodsList.Exists(slot => slot.Name == qualified.Name && SlotLift.ErasesResult(slot.ReturnType)
                && SlotSignatures.Answers(slot, qualified, substitution, TypeSubstitution.Empty, interner: null));
    }

    public static bool Implements(Property qualified)
    {
        return Contract(qualified.ImplementedClosing) is var (definition, substitution)
            && definition.PropertiesList.Find(slot => slot.Name == qualified.Name && SlotLift.ErasesResult(slot.Type)) is { } slot
            && Spelled(slot.Type, substitution) != TypeNameEmitter.Emit(qualified.Type);
    }

    private static (AbstractType Definition, TypeSubstitution Substitution)? Contract(IMistType? closing)
    {
        return closing is not null && SlotLift.Definition(closing) is AbstractType definition
            ? (definition, TypeSubstitution.ForReceiver(closing as ConstructedType))
            : null;
    }

    private static void EmitMethod(Closing closing, Method slot, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var (type, reached, _, substitution, fillers, bridged) = closing;
        var qualified = QualifiedAnswers.Method(type, reached, slot, substitution, interner: null);

        if(slot.Body is not null && qualified is null)
        {
            return;
        }

        var filler = qualified is not null ? null : fillers.FirstOrDefault(filler => filler.Method is { } own && own.Name == slot.Name
            && SlotSignatures.Answers(slot, own, substitution, filler.Substitution, interner: null));
        var source = qualified ?? filler?.Method;

        ReportParameters(closing, slot, source, filler?.Substitution ?? TypeSubstitution.Empty, diagnostics);

        if(source is null || !SlotLift.ErasesResult(slot.ReturnType) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
            || AsyncSlotBridgeEmitter.IsWithheld(slot, reached)
            || (filler is not null && ImplementsImplicitly(slot, source, substitution, filler.Substitution)))
        {
            return;
        }

        foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
        {
            using var copy = TypeEmitter.Copying(slot, source, arguments);
            SlotBridgeBody.EmitForwarder(type, slot, source, closing.InterfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted);
        }
    }

    private static bool ImplementsImplicitly(Method slot, Method answer, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        return Spelled(slot.ReturnType, SlotSignatures.Closing(slot, answer, substitution)) == Spelled(answer.ReturnType, inherited)
            && OverloadNames.Spelled(slot) == OverloadNames.Spelled(answer)
            && !AsyncPromotion.IsPromoted(answer)
            && !ConstraintSlotBridgeEmitter.Diverges(slot, answer, substitution, inherited);
    }

    private static void EmitProperty(Closing closing, Property slot, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var (type, reached, _, substitution, fillers, _) = closing;

        if(!SlotLift.ErasesResult(slot.Type) || slot.Modifiers.IsRef
            || ConformanceAnswers.Property(slot, substitution, fillers, mappings: null, interner: null, type, reached) is not { } answer
            || !Widens(closing, slot.Type, answer.Member.Type, answer.Source, slot.Setter, slot.Name, diagnostics))
        {
            return;
        }

        var member = answer.Member.ImplementedClosing is null ? IdentifierSpelling.Of(answer.Member.Name) : QualifiedCall.HiddenName(answer.Member);
        EmitRead(closing, slot.Type, IdentifierSpelling.Of(slot.Name), $"this.{member}", writer, ref anyEmitted);
    }

    private static void EmitIndexer(Closing closing, Indexer slot, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        const string name = "this[]";

        if(slot.Modifiers.IsRef || closing.Fillers.FirstOrDefault(filler => filler.Indexer is { } own
            && SlotSignatures.Answers(slot, own, closing.Substitution, filler.Substitution, interner: null)) is not { Indexer: { } answer } filler)
        {
            return;
        }

        foreach(var (declared, supplied) in slot.ParametersList.Zip(answer.ParametersList))
        {
            if(SlotLift.ErasesResult(declared.Type) && Spelled(declared.Type, closing.Substitution) != Spelled(supplied.Type, filler.Substitution))
            {
                ReportParameter(declared.Name, declared.Type, name, closing.Definition, diagnostics);
            }
        }

        if(!SlotLift.ErasesResult(slot.Type) || !Widens(closing, slot.Type, answer.Type, filler.Substitution, slot.Setter, name, diagnostics))
        {
            return;
        }

        using var closed = TypeNameEmitter.Substituting(closing.Substitution);
        var parameters = ParameterEmitter.Emit(slot.ParametersList, diagnostics, isIndexer: true);
        var arguments = slot.ParametersList.Select(parameter => ArgumentKeywords.For(parameter) + IdentifierSpelling.Of(parameter.Name));

        if(OverloadNames.Marker(slot) is { } declaredMarker)
        {
            parameters = $"{OverloadNames.MarkerParameter(declaredMarker)}, {parameters}";
        }

        if(OverloadNames.Marker(answer) is { } marker)
        {
            arguments = arguments.Prepend(OverloadNames.MarkerArgument(marker));
        }

        EmitRead(closing, slot.Type, $"this[{parameters}]", $"this[{string.Join(", ", arguments)}]", writer, ref anyEmitted);
    }

    private static void EmitRead(Closing closing, IMistType type, string member, string read, CSharpWriter writer, ref bool anyEmitted)
    {
        var name = $"{closing.InterfaceName}.{member}";

        if(closing.Bridged.Add(name))
        {
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"{Spelled(type, closing.Substitution)} {name} => {read};");
        }
    }

    private static bool Widens(Closing closing, IMistType slot, IMistType answer, TypeSubstitution source, PropertyAccessor? setter,
        string member, DiagnosticBag diagnostics)
    {
        if(Spelled(slot, closing.Substitution) == Spelled(answer, source))
        {
            return false;
        }

        if(setter is not null)
        {
            ReportParameter("value", slot, member, closing.Definition, diagnostics);
        }

        return setter is null;
    }

    private static string Spelled(IMistType type, TypeSubstitution substitution)
    {
        using var closed = TypeNameEmitter.Substituting(substitution);
        return TypeNameEmitter.Emit(type);
    }

    private static void ReportParameters(Closing closing, Method slot, Method? source, TypeSubstitution inherited, DiagnosticBag diagnostics)
    {
        if(!slot.ParametersList.Exists(parameter => SlotLift.ErasesResult(parameter.Type)))
        {
            return;
        }

        var (type, _, definition, substitution, _, _) = closing;
        var declared = type.MethodsList.Exists(own => own.Name == slot.Name)
            && SlotLift.Reached(type).Any(listed => ReferenceEquals(SlotLift.Definition(listed), definition));
        var renaming = source is null ? substitution : SlotSignatures.Closing(slot, source, substitution);
        var narrowed = ValuePack.Expand(slot.ParametersList, renaming, interner: null)
            .Zip(source?.ParametersList ?? [])
            .Where(pair => SlotLift.ErasesResult(pair.First.Type) && Spelled(pair.First.Type, renaming) != Spelled(pair.Second.Type, inherited))
            .Select(pair => pair.First.Name).ToList();

        foreach(var parameter in slot.ParametersList)
        {
            if((declared && SlotLift.Erased(parameter.Type) is not null) || narrowed.Contains(parameter.Name))
            {
                ReportParameter(parameter.Name, parameter.Type, slot.Name, definition, diagnostics);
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
                DiagnosticSnapshot.Type(SlotLift.Definition(OptionalUnion.InnerType(type) ?? type)));
        }
    }

    private sealed record Closing(
        ConcreteType Conformer, IMistType Type, AbstractType Definition, TypeSubstitution Substitution,
        IReadOnlyList<ConformanceAnalyzer.Filler> Fillers, HashSet<string> Bridged)
    {
        public string InterfaceName { get; } = TypeNameEmitter.Emit(SlotLift.Base(Type, Conformer) ?? Type);
    }
}