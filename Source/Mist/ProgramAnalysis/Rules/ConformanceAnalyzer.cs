using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A default fills only its own slot: a derived abstract's restatement hides the base slot and leaves
/// the conformer responsible. Readonly and purity promises constrain the answering member, not its type;
/// <see cref="PurityInference"/> supplies inferred promises, so mutable types can satisfy readonly slots.
/// </summary>
internal sealed class ConformanceAnalyzer : IProgramAnalyzer
{
    public string Id => "abstract-conformance-checking";

    public void Analyze(AnalysisContext context)
    {
        var inference = context.Purity;
        var signatures = new Lazy<Signatures>(() => OwnershipResults.Of(context).Signatures);
        var slotViews = new AbstractSlotViews(context);

        foreach(var type in context.Types)
        {
            if(type is not ConcreteType { DeclarationNode: { } node } concrete)
            {
                continue;
            }

            var fillers = Fillers(concrete).ToList();
            var reached = ReachedTypes(concrete.BaseAbstractTypes, context.Model.TypeInterner, concrete).ToList();
            var definitions = reached.ConvertAll(each => each.Abstract);

            foreach(var (closing, abstractType, substitution) in reached)
            {
                CheckSlots(context, inference, signatures, slotViews, concrete, node, (closing, abstractType, substitution), fillers, mappings: null, definitions);
                CheckTypeSlots(context, concrete, node, closing, abstractType, substitution, conformance: null);
            }

            CheckConformances(context, inference, signatures, slotViews, concrete, fillers);

            if(concrete is StructType { IsReadonly: true, BaseType: not null } derived)
            {
                CheckInheritedSets(context, derived, node, fillers);
            }
        }
    }

    private static void CheckInheritedSets(AnalysisContext context, StructType derived, SyntaxNode at, List<Filler> fillers)
    {
        var interner = context.Model.TypeInterner;
        foreach(var (inherited, mappings) in InheritedAbstracts.HeldBy(derived))
        {
            foreach(var (closing, abstractType, substitution) in ReachedTypes([inherited], interner, derived))
            {
                foreach(var slot in abstractType.PropertiesList.Where(slot => IsPropertySlot(slot) && slot.Setter is { IsInit: false }))
                {
                    if(ConformanceAnswers.Property(slot, substitution, fillers, mappings, interner, derived, closing)?.Member is { } answer && ReadonlyStorage.IsAutomatic(answer)
                        && (answer.ImplementedClosing is not null || !ConformanceAnswers.SetsElsewhere(derived, closing, slot, answer, mappings)))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.PropertySlotAccessorMissing, at, [],
                            DiagnosticSnapshot.Type(derived), new NameValue(answer.Name), new EnumValue("set"), DiagnosticSnapshot.Type(abstractType));
                    }
                }
            }
        }
    }

    private static void CheckConformances(AnalysisContext context, PurityInference inference, Lazy<Signatures> signatures, AbstractSlotViews slotViews, ConcreteType concrete, List<Filler> fillers)
    {
        var reached = concrete.BaseAbstractTypes.Select(Name).ToHashSet(StringComparer.Ordinal);

        foreach(var conformance in concrete.ConformancesList)
        {
            if(!reached.Add(Name(conformance.AbstractType)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.RedundantConformance, conformance.DeclarationNode, [],
                    DiagnosticSnapshot.Type(concrete), DiagnosticSnapshot.Type(conformance.AbstractType));
                continue;
            }

            var conformed = ReachedTypes([conformance.AbstractType], context.Model.TypeInterner, concrete).ToList();
            var definitions = conformed.ConvertAll(each => each.Abstract);

            foreach(var (closing, abstractType, substitution) in conformed)
            {
                CheckSlots(context, inference, signatures, slotViews, concrete, conformance.DeclarationNode, (closing, abstractType, substitution), fillers, conformance, definitions);
                CheckTypeSlots(context, concrete, conformance.DeclarationNode, closing, abstractType, substitution, conformance);
            }
        }
    }

    private static void CheckSlots(
        AnalysisContext context, PurityInference inference, Lazy<Signatures> signatures, AbstractSlotViews slotViews, ConcreteType concrete, SyntaxNode at,
        (IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution) reaching,
        List<Filler> fillers, ConformanceDeclaration? mappings, IReadOnlyList<AbstractType> reached)
    {
        var interner = context.Model.TypeInterner;
        var (closing, abstractType, substitution) = reaching;

        foreach(var slot in abstractType.MethodsList.Where(method => !method.Modifiers.IsStatic))
        {
            var answer = ConformanceAnswers.Method(slot, substitution, fillers, mappings, interner, closing: closing, conformer: concrete);
            var answering = answer?.Member;

            if(answering is not null)
            {
                if(RefSignatureMismatch(slot, answering, answer!.Target, answer.Source, interner) is { } view)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.AbstractRefViewMismatch, answering.DeclarationNode ?? at, [],
                        new NameValue(answering.Name), DiagnosticSnapshot.Type(view));
                    continue;
                }

                slotViews.Check(slot, answer!, answering.DeclarationNode ?? at);
                _ = Strengthened(context, concrete, abstractType, slot, answer!, substitution, answering.DeclarationNode ?? at);

                if(CloneCalls.IsSlot(slot) && OwnershipReports.CloneSlotLevel(concrete, slot, answering, signatures.Value, answering.DeclarationNode ?? at) is { } level)
                {
                    context.Report(level.Descriptor, level.At, level.About, level.Args);
                }

                if(SlotSignatures.OwesOwnedReturn(slot, substitution, interner, context.Model.Clones) && !SlotSignatures.ReturnsOwned(answering))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.SlotReturnNotOwned, answering.DeclarationNode ?? at, [],
                        DiagnosticSnapshot.Type(concrete), new NameValue(SlotSignatures.Display(slot, substitution, interner, owed: true)), DiagnosticSnapshot.Type(abstractType), new NameValue(answering.Name));
                }

                var kept = slot is not { Modifiers.IsReadonly: true } || inference.IsReadonly(answering);
                if(!kept)
                {
                    ReportContract(context, concrete, abstractType, answering.Name, answering.DeclarationNode ?? at);
                }

                kept &= CheckPromise(context, inference.ThroughSlot(slot, answering), concrete, abstractType, slot.Name, slot.Modifiers, answering.Name, answering.DeclarationNode ?? at);

                // A filler that breaks the slot's promise needs a higher level for the same write, so the level is judged only once the promise is kept.
                if(kept && !CloneCalls.IsSlot(slot))
                {
                    CheckLevel(context, concrete, abstractType, (slot.Name, answering.Name), signatures.Value.Of(slot).Level, signatures.Value.Of(answering).Level, answering.DeclarationNode ?? at);
                }

                continue;
            }

            if(NativeDefaults.Answer(slot, abstractType, reached) || mappings?.UnresolvedTargets.Contains(slot.Name) == true
                || QualifiedAnswers.Claims(concrete, closing, slot.Name))
            {
                continue;
            }

            var synthesizedDrop = slot.Name == "Drop" && SlotFillers.HasSynthesizedDrop(concrete);
            if(synthesizedDrop && SlotFillers.MatchesSynthesizedDrop(slot, substitution, interner))
            {
                if(Promise.Declared(slot.Modifiers) != Promise.None)
                {
                    var kept = inference.ThroughSlot(slot, concrete);
                    if(slot.Modifiers.IsReadonly && !kept.Readonly)
                    {
                        ReportContract(context, concrete, abstractType, slot.Name, at);
                    }

                    _ = CheckPromise(context, kept, concrete, abstractType, slot.Name, slot.Modifiers, slot.Name, at);
                }

                continue;
            }

            if(slot.Body is not null && !ConformanceAnswers.IsAmbiguous(slot, substitution, fillers, interner))
            {
                continue;
            }

            ReportUnanswered(
                context, concrete, at, abstractType, mappings, SlotSignatures.Display(slot, substitution, interner),
                slot.Name, synthesizedDrop || fillers.Any(filler => filler.Method?.Name == slot.Name));
        }

        foreach(var slot in abstractType.PropertiesList.Where(IsPropertySlot))
        {
            var answer = ConformanceAnswers.Property(slot, substitution, fillers, mappings, interner, concrete, closing)?.Member;

            if(answer is null && (mappings?.UnresolvedTargets.Contains(slot.Name) == true || QualifiedAnswers.Claims(concrete, closing, slot.Name)))
            {
                continue;
            }

            if(answer is null)
            {
                ReportUnanswered(
                    context, concrete, at, abstractType, mappings, $"{TypeDisplay.Mist(substitution.Apply(slot.Type, interner))} {slot.Name}",
                    slot.Name, fillers.Any(filler => filler.Property?.Name == slot.Name));
                continue;
            }

            _ = slotViews.CheckSignature(slot.Type, answer.Type, substitution, answer.Name, answer.DeclarationNode ?? at);
            var forwarded = answer.ImplementedClosing is not null || ConformsNatively(answer.DeclaringType, abstractType);
            var mapped = ConformanceAnswers.Mapped(concrete, closing, slot, answer);
            var holder = mapped is not null && mappings?.Mappings.Contains(mapped) == true ? mapped.Source.DeclaringType : null;
            var inherited = holder is not null && !ReferenceEquals(holder, concrete);
            foreach(var accessor in MissingAccessors(
                slot.Getter, slot.Setter, answer.Getter, answer.Setter, reaches, () => ConformanceAnswers.SetsElsewhere(concrete, closing, slot, answer, mappings),
                setsOnlyInConstruction: concrete is StructType { IsReadonly: true } && ReadonlyStorage.IsAutomatic(answer)))
            {
                ReportUnimplemented(
                    context, ProgramAnalysisDiagnostics.PropertySlotAccessorMissing, inherited ? at : answer.DeclarationNode ?? at, mappings,
                    DiagnosticSnapshot.Type(concrete), new NameValue(answer.Name), new EnumValue(accessor), DiagnosticSnapshot.Type(abstractType));
            }

            if(slot is { Getter: not null, Modifiers.IsReadonly: true } && answer.Getter is not null && !inference.IsReadonlyGetter(answer))
            {
                ReportContract(context, concrete, abstractType, answer.Name, answer.DeclarationNode ?? at);
                continue;
            }

            if(CheckAccessors(context, inference, concrete, abstractType, slot.Name, slot.Modifiers, slot.Getter, slot.Setter, answer.Name, answer.Getter, answer.Setter, answer.DeclarationNode ?? at)
                && slot.Getter is not null && answer.Getter is not null)
            {
                CheckLevel(context, concrete, abstractType, (slot.Name, answer.Name), signatures.Value.OfGetter(slot).Level, signatures.Value.OfGetter(answer).Level, answer.DeclarationNode ?? at);
            }

            bool reaches(Accessibility accessibility)
            {
                return forwarded || (mapped is not null && (holder is null || AccessDomains.Admits(concrete, concrete.Assembly, accessibility, holder)));
            }
        }

        foreach(var slot in abstractType.IndexersList.Where(indexer => IsSlot(indexer.Getter, indexer.Setter)))
        {
            var name = SlotSignatures.Display(slot, substitution, interner);

            if(ConformanceAnswers.Indexer(slot, substitution, fillers, interner) is not { } answer)
            {
                ReportUnanswered(context, concrete, at, abstractType, mappings, name, "this[]", fillers.Any(filler => filler.Indexer is not null));
                continue;
            }

            var location = answer.DeclarationNode ?? at;
            _ = slotViews.CheckSignature(slot.Type, answer.Type, substitution, "this[]", location);
            foreach(var (declared, supplied) in slot.ParametersList.Zip(answer.ParametersList))
            {
                _ = slotViews.CheckSignature(declared.Type, supplied.Type, substitution, "this[]", location, includeDirectView: true);
            }

            foreach(var accessor in MissingAccessors(
                slot.Getter, slot.Setter, answer.Getter, answer.Setter, _ => ConformsNatively(answer.DeclaringType, abstractType),
                () => ConformanceAnswers.SetsElsewhere(concrete, closing, slot)))
            {
                ReportUnimplemented(
                    context, ProgramAnalysisDiagnostics.PropertySlotAccessorMissing, location, mappings,
                    DiagnosticSnapshot.Type(concrete), new NameValue(SlotSignatures.Name(slot, substitution, interner)), new EnumValue(accessor), DiagnosticSnapshot.Type(abstractType));
            }

            if(slot is { Getter: not null, Modifiers.IsReadonly: true } && answer.Getter is not null && !inference.IsReadonlyGetter(answer))
            {
                ReportContract(context, concrete, abstractType, name, answer.DeclarationNode ?? at);
                continue;
            }

            if(CheckAccessors(context, inference, concrete, abstractType, name, slot.Modifiers, slot.Getter, slot.Setter, name, answer.Getter, answer.Setter, answer.DeclarationNode ?? at)
                && slot.Getter is not null && answer.Getter is not null)
            {
                CheckLevel(context, concrete, abstractType, (name, name), signatures.Value.OfGetter(slot).Level, signatures.Value.OfGetter(answer).Level, answer.DeclarationNode ?? at);
            }
        }
    }

    private static void CheckLevel(
        AnalysisContext context, ConcreteType concrete, AbstractType abstractType, (string Slot, string Filler) named, ThisTier available, ThisTier required, SyntaxNode at)
    {
        if(OwnershipReports.SlotLevel(concrete, abstractType, named, available, required, at) is { } level)
        {
            context.Report(level.Descriptor, level.At, level.About, level.Args);
        }
    }

    internal static IMistType? RefSignatureMismatch(Method slot, Method answer, TypeSubstitution target, TypeSubstitution source, TypeInterner? interner)
    {
        if(slot.Modifiers.IsRef && answer.Modifiers.IsRef && mismatch(slot.ReturnType, answer.ReturnType) is { } result)
        {
            return result;
        }

        foreach(var (declared, supplied) in slot.ParametersList.Zip(answer.ParametersList))
        {
            if(declared.Modifier.IsRef && supplied.Modifier.IsRef && mismatch(declared.Type, supplied.Type) is { } parameter)
            {
                return parameter;
            }
        }

        return null;

        IMistType? mismatch(IMistType declared, IMistType supplied)
        {
            var closed = target.Apply(declared, interner);
            return AbstractCallTypes.RequiresNominalConstruction(declared, closed) && AbstractCallTypes.IsConstructedView(supplied)
                && AbstractCallTypes.IsConstructedView(source.Apply(supplied, interner)) ? closed : null;
        }
    }

    private static bool Strengthened(
        AnalysisContext context, ConcreteType concrete, AbstractType abstractType, Method slot, ConformanceAnswers.MethodAnswer answer,
        TypeSubstitution substitution, SyntaxNode at)
    {
        var interner = context.Model.TypeInterner;
        var found = false;

        foreach(var (parameter, constraint) in SlotSignatures.Strengthened(slot, answer.Member, substitution, answer.Source, at, interner))
        {
            context.Report(
                ProgramAnalysisDiagnostics.SlotConstraintStrengthened, at, [],
                DiagnosticSnapshot.Type(concrete), new NameValue(SlotSignatures.Display(slot, substitution, interner)), DiagnosticSnapshot.Type(abstractType),
                new NameValue(answer.Member.Name),
                new OptionalValue(SlotKind.Type, constraint is TypeConstraint typed ? DiagnosticSnapshot.Type(typed.ConstraintType) : null),
                new OptionalValue(SlotKind.Name, constraint is TypeConstraint ? null : new NameValue(Spelled(constraint))), new NameValue(parameter.Name));
            found = true;
        }

        return found;
    }

    internal static string Spelled(TypeParameterConstraint constraint)
    {
        return constraint switch
        {
            ConstructorConstraint constructor => $"new({string.Join(", ", constructor.ParameterTypes.Select(TypeDisplay.Mist))})",
            _ => constraint.Kind.ToString().ToLowerInvariant(),
        };
    }

    private static bool CheckAccessors(
        AnalysisContext context, PurityInference inference, ConcreteType concrete, AbstractType abstractType,
        string slot, MemberModifiers declared, PropertyAccessor? slotGetter, PropertyAccessor? slotSetter,
        string member, PropertyAccessor? getter, PropertyAccessor? setter, SyntaxNode at)
    {
        foreach(var (required, answering) in AnsweringAccessors(slotGetter, slotSetter, getter, setter))
        {
            if(!CheckPromise(context, inference.Of(answering), concrete, abstractType, slot, required.OwnModifiers ?? declared, member, at))
            {
                return false;
            }
        }

        return true;
    }

    private static void ReportUnanswered(
        AnalysisContext context, ConcreteType concrete, SyntaxNode at, AbstractType abstractType, ConformanceDeclaration? mappings,
        string signature, string member, bool named)
    {
        if(InheritsUnseen(concrete))
        {
            return;
        }

        if(mappings is not null)
        {
            ReportUnimplemented(
                context, ProgramAnalysisDiagnostics.ConformanceSlotUnanswered, at, mappings,
                DiagnosticSnapshot.Type(concrete), DiagnosticSnapshot.Type(abstractType), new NameValue(signature));
        }
        else
        {
            context.Report(
                named ? ProgramAnalysisDiagnostics.SlotSignatureMismatch : ProgramAnalysisDiagnostics.SlotNotFilled, at, [],
                DiagnosticSnapshot.Type(concrete), new NameValue(signature), DiagnosticSnapshot.Type(abstractType), new NameValue(member));
        }
    }

    private static void ReportUnimplemented(
        AnalysisContext context, MistDiagnostic descriptor, SyntaxNode at, ConformanceDeclaration? conformance, params ReadOnlySpan<SlotValue> args)
    {
        if(conformance is { ConformingType: ConcreteType { CloneSource: not null } })
        {
            context.ReportAtConformance(descriptor, conformance, args);
        }
        else
        {
            context.Report(descriptor, at, [], args);
        }
    }

    private static bool InheritsUnseen(ConcreteType concrete)
    {
        for(IMistType? current = concrete; current is not null;)
        {
            if((current is ConstructedType constructed ? constructed.Definition : current) is not ConcreteType type)
            {
                return false;
            }

            if(type.BaseUnresolved)
            {
                return true;
            }

            current = type.BaseType;
        }

        return false;
    }

    private static void ReportContract(AnalysisContext context, ConcreteType concrete, AbstractType abstractType, string member, SyntaxNode at)
    {
        context.Report(
            ProgramAnalysisDiagnostics.ReadonlyContractNotMet, at, [],
            new NameValue(member), DiagnosticSnapshot.Type(concrete), DiagnosticSnapshot.Type(abstractType));
    }

    private static bool CheckPromise(
        AnalysisContext context, Promise kept, ConcreteType concrete, AbstractType abstractType,
        string slot, MemberModifiers declared, string member, SyntaxNode at)
    {
        var required = Promise.Declared(declared);

        if(required is not ({ Local: true } or { Pure: true }))
        {
            return true;
        }

        if(required.Meet(kept) == required)
        {
            return true;
        }

        context.Report(
            ProgramAnalysisDiagnostics.PurityContractNotMet, at, [],
            new NameValue(member), DiagnosticSnapshot.Type(concrete), new EnumValue(required.Display), new NameValue(slot), DiagnosticSnapshot.Type(abstractType), new EnumValue(kept.Display));
        return false;
    }

    private static IEnumerable<(PropertyAccessor Required, PropertyAccessor Answering)> AnsweringAccessors(
        PropertyAccessor? slotGetter, PropertyAccessor? slotSetter, PropertyAccessor? getter, PropertyAccessor? setter)
    {
        if(slotGetter is not null && getter is not null)
        {
            yield return (slotGetter, getter);
        }

        if(slotSetter is not null && setter is not null)
        {
            yield return (slotSetter, setter);
        }
    }

    private static void CheckTypeSlots(
        AnalysisContext context, ConcreteType concrete, SyntaxNode at, IMistType closing, AbstractType abstractType, TypeSubstitution substitution, ConformanceDeclaration? conformance)
    {
        foreach(var slot in abstractType.TypeSlotsList)
        {
            if(TypeSlots.Filler(slot, concrete) is not { } filler)
            {
                ReportUnimplemented(
                    context, ProgramAnalysisDiagnostics.TypeSlotUnfilled, at,
                    concrete.CloneSource is { } source && TypeSlots.Filler(slot, source) is not null ? null : conformance,
                    DiagnosticSnapshot.Type(concrete), new NameValue(MistType.StripArity(slot.Name)), DiagnosticSnapshot.Type(abstractType));
                continue;
            }

            if(slot.HasInvalidConstraints)
            {
                continue;
            }

            // A generic alias is judged by what every application of the slot expands to: its target over the slot's own parameters.
            var judged = filler is TypeAlias { AliasedType: { } aliased } alias
                ? TypeSubstitution.ForParameters(alias.TypeParametersList, slot.TypeParametersList).Apply(aliased, context.Model.TypeInterner)
                : filler;

            foreach(var constraint in slot.ConstraintsList)
            {
                var satisfied = Filled(constraint, closing, substitution, concrete, context.Model.TypeInterner) switch
                {
                    TypeConstraint typed => ConversionClassifier.Classify(judged, substitution.Apply(typed.ConstraintType, context.Model.TypeInterner), context.Model.TypeInterner)
                        is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified,
                    var filled and (KeywordConstraint { Kind: TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Struct } or ConstructorConstraint)
                        => ConstraintAnalyzer.Admits(judged, filled, substitution, context.Model.TypeInterner, context.Model.Clones),
                    KeywordConstraint { Kind: TypeParameterConstraintKind.Stampable } => Stampability.IsStampable(judged),
                    _ => true,
                };

                if(!satisfied)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.TypeSlotConstraintNotSatisfied, at, [],
                        DiagnosticSnapshot.Type(filler),
                        new OptionalValue(SlotKind.Type, constraint is TypeConstraint typed ? DiagnosticSnapshot.Type(typed.ConstraintType) : null),
                        new OptionalValue(SlotKind.Name, constraint is TypeConstraint ? null : new NameValue(Spelled(constraint))),
                        DiagnosticSnapshot.Type(abstractType), new NameValue(MistType.StripArity(slot.Name)));
                }
            }
        }
    }

    /// <summary>
    /// <see cref="TypeSlots.Closing"/> binds no slot that has type parameters, so a constructor constraint that takes
    /// one is closed here on what the conformer fills it with. Only a whole input is: C# spells the slot as its bound,
    /// and a constructed type over that bound is another type than the one over the filler.
    /// </summary>
    private static TypeParameterConstraint Filled(
        TypeParameterConstraint constraint, IMistType closing, TypeSubstitution substitution, ConcreteType conformer, TypeInterner interner)
    {
        return constraint is ConstructorConstraint constructor && constructor.ParameterTypes.Any(appliesSlot)
            ? new ConstructorConstraint([.. constructor.ParameterTypes.Select(type =>
                appliesSlot(type) ? TypeSlots.Applied(substitution.Apply(type, interner), closing, conformer) : type)])
            : constraint;

        static bool appliesSlot(IMistType type)
        {
            return type is ConstructedType { Definition: TypeSlot };
        }
    }

    private static bool IsPropertySlot(Property property)
    {
        return !property.Modifiers.IsStatic && IsSlot(property.Getter, property.Setter);
    }

    private static bool IsSlot(PropertyAccessor? getter, PropertyAccessor? setter)
    {
        return (getter is not null || setter is not null)
            && getter is not { Body: not null } and not { ExpressionBody: not null }
            && setter is not { Body: not null } and not { ExpressionBody: not null };
    }

    internal static IEnumerable<string> MissingAccessors(
        PropertyAccessor? slotGetter, PropertyAccessor? slotSetter, PropertyAccessor? getter, PropertyAccessor? setter, Func<Accessibility, bool> forwards,
        Func<bool> setsElsewhere, bool setsOnlyInConstruction = false)
    {
        if(slotGetter is not null && !answers(getter))
        {
            yield return "get";
        }

        if(slotSetter is not null && (!answers(setter) || ((setter is { IsInit: true } || setsOnlyInConstruction) && !slotSetter.IsInit && !setsElsewhere())))
        {
            yield return "set";
        }

        bool answers(PropertyAccessor? accessor)
        {
            return accessor is not null && (accessor.Accessibility == Accessibility.Public || forwards(accessor.Accessibility));
        }
    }

    private static bool ConformsNatively(MemberType? declaring, AbstractType abstractType)
    {
        return declaring is ConcreteType { Assembly.Kind: MistAssemblyKind.Ambient }
            && Reached(declaring.BaseAbstractTypes, interner: null).Any(each => ReferenceEquals(each.Abstract, abstractType));
    }

    internal static IEnumerable<(AbstractType Abstract, TypeSubstitution Substitution)> Reached(
        IEnumerable<IMistType> roots, TypeInterner? interner, MemberType? conformer = null)
    {
        return ReachedTypes(roots, interner, conformer).Select(each => (each.Abstract, each.Substitution));
    }

    internal static IEnumerable<(IMistType Type, AbstractType Abstract, TypeSubstitution Substitution)> ReachedTypes(
        IEnumerable<IMistType> roots, TypeInterner? interner, MemberType? conformer, TypeSubstitution? receiver = null)
    {
        var reached = AbstractInheritance.Reached(roots, interner).ToList();
        var slots = conformer is null ? TypeSubstitution.Empty : TypeSlots.Closing(conformer, reached.Select(each => each.Definition));
        if(receiver is not null && slots.Bindings.Count > 0)
        {
            slots = TypeSubstitution.ForParameters([.. slots.Bindings.Keys], [.. slots.Bindings.Values.Select(type => receiver.Apply(type, interner))]);
        }

        foreach(var (type, definition, substitution) in reached)
        {
            yield return (type, definition, substitution.Extend(slots));
        }
    }

    internal static IEnumerable<Filler> Fillers(IMistType receiver)
    {
        foreach(var (type, _, substitution) in ReceiverChain(receiver))
        {
            foreach(var method in type.MethodsList.Where(method => IsPublicInstance(method.Modifiers)))
            {
                yield return new Filler(method, null, null, substitution) { Receiver = receiver };
            }

            if(type.DerivedClone is { } derived)
            {
                yield return new Filler(derived, null, null, substitution) { Receiver = receiver };
            }

            foreach(var property in type.PropertiesList.Where(property => IsPublicInstance(property.Modifiers)))
            {
                yield return new Filler(null, property, null, substitution);
            }

            foreach(var indexer in type.IndexersList.Where(indexer => IsPublicInstance(indexer.Modifiers)))
            {
                yield return new Filler(null, null, indexer, substitution);
            }
        }
    }

    internal static IEnumerable<(ConcreteType Type, IMistType Reached, TypeSubstitution Substitution)> ReceiverChain(IMistType receiver)
    {
        var substitution = TypeSubstitution.Empty;
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = receiver;
            current is not null && (current is ConstructedType constructed ? constructed.Definition : current) is ConcreteType type && seen.Add(type);)
        {
            substitution = substitution.Extend(TypeSubstitution.ForReceiver(current as ConstructedType));
            yield return (type, current, substitution);
            current = type.BaseType is { } baseType ? substitution.Apply(baseType, interner: null) : null;
        }
    }

    private static bool IsPublicInstance(MemberModifiers modifiers)
    {
        return modifiers is { Accessibility: Accessibility.Public, IsStatic: false };
    }

    private static string Name(IMistType type)
    {
        return type.FullyQualifiedName;
    }

    internal sealed record Filler(Method? Method, Property? Property, Indexer? Indexer, TypeSubstitution Substitution)
    {
        public IMistType? Receiver { get; init; }
    }
}