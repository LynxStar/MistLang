using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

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
        IReadOnlyCollection<(Method Slot, string Signature)>? explicitDispatchers = null, IReadOnlyList<IMistType>? reimplemented = null, VariadicUseRegistry? uses = null)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var bridged = (explicitDispatchers ?? []).Select(dispatch => dispatch.Signature).ToHashSet(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type), interner: null, type))
        {
            var closing = new Closing(type, reached, definition, substitution, fillers, bridged) { Uses = uses };

            foreach(var slot in definition.MethodsList)
            {
                EmitMethod(closing, slot, writer, diagnostics, ref anyEmitted);
                EmitRestrictedCopies(closing, slot, writer, diagnostics, ref anyEmitted);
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

        EmitFilledDefaults(type, reimplemented ?? [], fillers, bridged, writer, diagnostics, ref anyEmitted, uses);
    }

    /// <summary>
    /// C# reports a required slot whose return type nothing matches, but keeps the interface's default for one that has a
    /// body, so every abstract the type implements is searched here, a base class's that it implements again included. A
    /// member that fills a slot whose erased parameter it spells as its own type is refused, because no forwarder can
    /// narrow the argument and the default may not run in the member's place. One whose signature is not exactly the
    /// slot's closed signature does not fill the slot, which keeps its default.
    /// </summary>
    private static void EmitFilledDefaults(
        ConcreteType type, IReadOnlyList<IMistType> reimplemented, IReadOnlyList<ConformanceAnalyzer.Filler> fillers,
        HashSet<string> bridged, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, VariadicUseRegistry? uses)
    {
        foreach(var (reached, definition, substitution) in ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type).Concat(reimplemented), interner: null, type))
        {
            foreach(var slot in definition.MethodsList)
            {
                if(FillingDefault(type, reached, slot, substitution, fillers) is not { Member: var source } answer
                    || RefusesNarrowed(type, slot, answer, definition, diagnostics) || !SlotLift.ErasesResult(Result(slot)))
                {
                    continue;
                }

                var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
                {
                    using var copy = TypeEmitter.Copying(slot, source, arguments);
                    SlotBridgeBody.EmitForwarder(type, slot, source, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: uses);
                }
            }
        }
    }

    private static ConformanceAnswers.MethodAnswer? FillingDefault(
        ConcreteType type, IMistType reached, Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        return slot is { Body: not null, Modifiers.IsStatic: false }
            && (SlotLift.ErasesResult(Result(slot)) || slot.ParametersList.Exists(parameter => SlotLift.ErasesResult(parameter.Type)))
            && !AbstractDispatch.Dispatched(slot) && PackSlotBridgeEmitter.Arguments(slot, substitution) is null
            && QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is null
            && ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, Filling(type, reached, slot, substitution, fillers), mappings: null, interner: null, type) is { } answer
            && ConformanceAnswers.Mapped(type, reached, slot, substitution, answer.Member, interner: null) is null
            ? answer
            : null;
    }

    private static List<ConformanceAnalyzer.Filler> Filling(
        ConcreteType type, IMistType reached, Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        return [.. fillers.Where(filler => filler.Method is { } method && method.Name == slot.Name
            && fills(filler, slot.ReturnType, method.ReturnType, method)
            && ValuePack.Expand(slot.ParametersList, SlotSignatures.Closing(slot, method, substitution), interner: null) is var parameters
            && parameters.Count == method.ParametersList.Count
            && parameters.Zip(method.ParametersList).All(pair => fills(filler, pair.First.Type, pair.Second.Type, method)))];

        bool fills(ConformanceAnalyzer.Filler filler, IMistType declared, IMistType supplied, Method method)
        {
            return SlotSignatures.Agree(
                TypeSlots.Applied(SlotSignatures.Closing(slot, method, substitution).Apply(declared, interner: null), reached, type),
                filler.Substitution.Apply(supplied, interner: null));
        }
    }

    public static bool RefusesNarrowed(ConcreteType type, MethodMapping mapping, DiagnosticBag diagnostics)
    {
        var closing = SlotSignatures.Closing(mapping.Target, mapping.Source, TypeSubstitution.ForReceiver(mapping.Declarer as ConstructedType));
        return SlotLift.Definition(mapping.Declarer) is AbstractType definition
            && RefusesNarrowed(type, mapping.Target, new(mapping.Source, MappedSource(type, mapping.Source), closing), definition, diagnostics);
    }

    public static bool RefusesNarrowed(ConcreteType type, PropertyMapping mapping, DiagnosticBag diagnostics)
    {
        if(mapping.Target.Setter is null || !SlotLift.ErasesResult(mapping.Target.Type) || SlotLift.Definition(mapping.Declarer) is not AbstractType definition
            || Declared(mapping.Target.Type, TypeSubstitution.ForReceiver(mapping.Declarer as ConstructedType)) == Spelled(mapping.Source.Type, MappedSource(type, mapping.Source)))
        {
            return false;
        }

        ReportParameter("value", mapping.Target.Type, mapping.Target.Name, definition, diagnostics, mapping.Source.DeclarationNode ?? type.DeclarationNode);
        return true;
    }

    private static TypeSubstitution MappedSource(ConcreteType type, object source)
    {
        return ConformanceAnswers.SourceClosing(source, [.. ConformanceAnalyzer.Fillers(type)], type);
    }

    private static bool RefusesNarrowed(
        ConcreteType type, Method slot, ConformanceAnswers.MethodAnswer answer, AbstractType definition, DiagnosticBag diagnostics)
    {
        var narrowed = slot.ParametersList.Zip(answer.Member.ParametersList)
            .Where(pair => SlotLift.ErasesResult(pair.First.Type) && Declared(pair.First.Type, answer.Target) != Spelled(pair.Second.Type, answer.Source))
            .Select(pair => pair.First)
            .ToList();

        foreach(var parameter in narrowed)
        {
            ReportParameter(parameter.Name, parameter.Type, slot.Name, definition, diagnostics, answer.Member.DeclarationNode ?? type.DeclarationNode);
        }

        return narrowed.Count > 0;
    }

    public static bool Owns(ConcreteType type, IMistType reached, Method slot, TypeSubstitution substitution)
    {
        return SlotLift.Erased(Result(slot)) is not null
            || (SlotLift.ErasesResult(Result(slot))
                && (QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is { } qualified
                    ? !IsLeftToBaseClass(type, reached, slot, qualified, substitution)
                    : slot.Body is null || FillingDefault(type, reached, slot, substitution, [.. ConformanceAnalyzer.Fillers(type)]) is not null));
    }

    /// <summary>
    /// A base class's qualified member whose own forwarder C# already matches stays with C#'s interface mapping, as it does
    /// for a slot whose type is not erased. A lifted slot the deriving type refills names another C# interface, which the
    /// base class's forwarder does not implement. A base class that lists the closing of a required erased slot itself keeps
    /// its qualified member as the answer.
    /// </summary>
    private static bool IsLeftToBaseClass(ConcreteType type, IMistType reached, Method slot, Method qualified, TypeSubstitution substitution)
    {
        return type is ClassType && !ReferenceEquals(qualified.DeclaringType, type)
            && (slot.Body is not null || SlotLift.Erased(Result(slot)) is null || !ListsQualifiedClosing(qualified))
            && SlotLift.Lifted(reached).Count == 0
            && Declared(slot.ReturnType, SlotSignatures.Closing(slot, qualified, substitution))
                == Spelled(qualified.ReturnType, ConformanceAnswers.SourceClosing(qualified, [], type));
    }

    private static bool ListsQualifiedClosing(Method qualified)
    {
        return qualified is { DeclaringType: { } owner, ImplementedClosing: { } closing }
            && SlotLift.Reached(owner).Any(listed => ContextKeys.Same(listed, closing));
    }

    /// <summary>
    /// C#'s task is invariant, so a task of the conformer's own type is no task of the slot's bound, and the bridge has to
    /// await the answer before it can widen the result.
    /// </summary>
    public static bool AwaitsAnswer(Method slot)
    {
        return TaskResult.IsTask(slot.ReturnType) && SlotLift.ErasesResult(Result(slot));
    }

    private static IMistType Result(Method slot)
    {
        return TaskResult.Of(slot.ReturnType) ?? slot.ReturnType;
    }

    public static bool Implements(Method qualified)
    {
        return Contract(qualified.ImplementedClosing) is var (definition, substitution)
            && definition.MethodsList.Exists(slot => slot.Name == qualified.Name && SlotLift.ErasesResult(Result(slot))
                && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, qualified, substitution, TypeSubstitution.Empty, interner: null));
    }

    public static bool Implements(Property qualified)
    {
        return Contract(qualified.ImplementedClosing) is var (definition, substitution)
            && definition.PropertiesList.Find(slot => slot.Name == qualified.Name && SlotLift.ErasesResult(slot.Type)) is { } slot
            && Declared(slot.Type, substitution) != TypeNameEmitter.Emit(qualified.Type);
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
        var answer = Answer(closing, slot);
        var qualified = answer?.Member.ImplementedClosing is not null;

        if(slot.Body is not null && !qualified)
        {
            return;
        }

        var inherited = answer is null ? TypeSubstitution.Empty : ConformanceAnswers.SourceClosing(answer.Member, fillers, type);
        ReportParameters(closing, slot, answer?.Member, inherited, diagnostics);

        if(answer is not { Member: { } source } || !SlotLift.ErasesResult(Result(slot)) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
            || AsyncSlotBridgeEmitter.IsWithheld(slot, reached)
            || (!qualified && ConformanceAnswers.Mapped(type, reached, slot, substitution, source, interner: null) is not null)
            || (qualified ? IsLeftToBaseClass(type, reached, slot, source, substitution) : ImplementsImplicitly(type, slot, source, substitution, inherited)))
        {
            return;
        }

        foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
        {
            using var copy = TypeEmitter.Copying(slot, source, arguments);
            SlotBridgeBody.EmitForwarder(type, slot, source, closing.InterfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: closing.Uses);
        }
    }

    private static void EmitRestrictedCopies(Closing closing, Method slot, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var (type, reached, _, substitution, fillers, bridged) = closing;
        if(!UnionSpecialization.Specializes(slot) || Answer(closing, slot) is not { Member: { ImplementedClosing: null } source }
            || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
            || AbsorbedAbstracts.AnswersByMapping(type, reached, slot, substitution, source)
            || !ImplementsImplicitly(type, slot, source, substitution, ConformanceAnswers.SourceClosing(source, fillers, type)))
        {
            return;
        }

        foreach(var arguments in UnionSpecialization.CopiesOf(slot, source))
        {
            using var copy = TypeEmitter.Copying(slot, source, arguments);
            if(IsRestricted(type, source))
            {
                SlotBridgeBody.EmitForwarder(type, slot, source, closing.InterfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: closing.Uses);
            }
        }
    }

    public static bool Forwards(ConcreteType type, Method slot, ConformanceAnswers.MethodAnswer answer, TypeSubstitution substitution)
    {
        return (SlotLift.ErasesResult(Result(slot))
                && Declared(slot.ReturnType, SlotSignatures.Closing(slot, answer.Member, substitution)) != Spelled(answer.Member.ReturnType, answer.Source))
            || UnionSpecialization.CopiesOf(slot, answer.Member).All(arguments =>
            {
                using var copy = TypeEmitter.Copying(slot, answer.Member, arguments);
                return arguments is not null && IsRestricted(type, answer.Member);
            });
    }

    private static bool IsRestricted(ConcreteType type, Method source)
    {
        var owner = type is StructType ? type : source.DeclaringType;
        return UnionSpecialization.CopyAccessibility(source, owner, Accessibility.Public) != Accessibility.Public;
    }

    private static ConformanceAnswers.MethodAnswer? Answer(Closing closing, Method slot)
    {
        var (type, reached, _, substitution, fillers, _) = closing;
        var answer = ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, interner: null, type, reached);

        if(answer is not { Member: { ImplementedClosing: not null } qualified } || !Declares(closing, slot)
            || SlotLift.Erased(Result(slot)) is null || !IsLeftToBaseClass(type, reached, slot, qualified, substitution))
        {
            return answer;
        }

        var hidden = type.MethodsList.Where(own => own is { ImplementedClosing: null, Modifiers: { IsStatic: false, Accessibility: not Accessibility.Public } })
            .Select(own => new ConformanceAnalyzer.Filler(own, null, null, TypeSubstitution.Empty));
        return ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, [.. fillers, .. hidden], mappings: null, interner: null, type) ?? answer;
    }

    private static bool Declares(Closing closing, Method slot)
    {
        return slot.Body is null && closing.Conformer.MethodsList.Exists(own => own.Name == slot.Name)
            && SlotLift.Reached(closing.Conformer).Any(listed => ContextKeys.Same(listed, closing.Type));
    }

    private static bool ImplementsImplicitly(ConcreteType conformer, Method slot, Method answer, TypeSubstitution substitution, TypeSubstitution inherited)
    {
        return answer.Modifiers.Accessibility == Accessibility.Public && !MemberAccessibility.Confines(answer, conformer)
            && Declared(slot.ReturnType, SlotSignatures.Closing(slot, answer, substitution)) == Spelled(answer.ReturnType, inherited)
            && OverloadNames.Spelled(slot) == OverloadNames.Spelled(answer)
            && !AsyncPromotion.IsPromoted(answer)
            && !ConstraintSlotBridgeEmitter.Diverges(slot, answer, substitution, inherited);
    }

    private static void EmitProperty(Closing closing, Property slot, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var (type, reached, _, substitution, fillers, _) = closing;

        if(!SlotLift.ErasesResult(slot.Type) || slot.Modifiers.IsRef
            || ConformanceAnswers.Property(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, interner: null, type, reached) is not { } answer
            || (answer.Member.ImplementedClosing is null && ConformanceAnswers.Mapped(type, reached, slot, answer.Member) is not null)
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
            if(SlotLift.ErasesResult(declared.Type) && Declared(declared.Type, closing.Substitution) != Spelled(supplied.Type, filler.Substitution))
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
            writer.WriteLine($"{Declared(type, closing.Substitution)} {name} => {read};");
        }
    }

    private static bool Widens(Closing closing, IMistType slot, IMistType answer, TypeSubstitution source, PropertyAccessor? setter,
        string member, DiagnosticBag diagnostics)
    {
        if(Declared(slot, closing.Substitution) == Spelled(answer, source))
        {
            return false;
        }

        if(setter is not null)
        {
            ReportParameter("value", slot, member, closing.Definition, diagnostics);
        }

        return setter is null;
    }

    private static string Declared(IMistType slot, TypeSubstitution substitution)
    {
        using var closed = TypeNameEmitter.Substituting(substitution, abstractSignature: IsApplied(slot));
        return TypeNameEmitter.Emit(slot);
    }

    private static bool IsApplied(IMistType slot)
    {
        return (OptionalUnion.InnerType(slot) ?? slot) is AssociatedType { Arguments.Count: > 0 };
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
        var declared = Declares(closing, slot);
        var renaming = source is null ? substitution : SlotSignatures.Closing(slot, source, substitution);
        var narrowed = ValuePack.Expand(slot.ParametersList, renaming, interner: null)
            .Zip(source?.ParametersList ?? [])
            .Where(pair => SlotLift.ErasesResult(pair.First.Type) && Declared(pair.First.Type, renaming) != Spelled(pair.Second.Type, inherited))
            .Select(pair => pair.First.Name)
            .Concat(slot.ParametersList.Where(parameter => source is not null && IsApplied(parameter.Type)
                && Declared(parameter.Type, renaming) != Spelled(parameter.Type, renaming)).Select(parameter => parameter.Name))
            .ToList();

        foreach(var parameter in slot.ParametersList)
        {
            if((declared && SlotLift.Erased(parameter.Type) is not null) || narrowed.Contains(parameter.Name))
            {
                ReportParameter(parameter.Name, parameter.Type, slot.Name, definition, diagnostics);
            }
        }
    }

    private static void ReportParameter(string parameter, IMistType type, string member, AbstractType definition, DiagnosticBag diagnostics,
        SyntaxNode? at = null)
    {
        if((at ?? definition.DeclarationNode) is { } node)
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
        public VariadicUseRegistry? Uses { get; init; }

        public string InterfaceName { get; } = TypeNameEmitter.Emit(SlotLift.Base(Type, Conformer) ?? Type);
    }
}