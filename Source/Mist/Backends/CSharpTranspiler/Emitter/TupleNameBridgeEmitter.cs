using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Tuple element names take no part in a type's identity (assembly-type-provider 7.7), so a member fills a slot
/// whose tuples are named otherwise. C# refuses that member as an implicit implementation (CS8141) unless it names
/// no element at all. The slot is then implemented explicitly under its own names, and the member keeps the names
/// its direct callers read. <see cref="ConstraintSlotBridgeEmitter"/> writes a method's bridge and this class a
/// property's and an indexer's.
/// </summary>
internal static class TupleNameBridgeEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var written = new HashSet<string>(StringComparer.Ordinal);

        foreach(var (reached, definition, substitution) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null))
        {
            var closing = Closing(type, definition, substitution);

            foreach(var slot in definition.PropertiesList.Where(slot => !slot.Modifiers.IsStatic && SlotLift.Erased(slot.Type) is null))
            {
                if(QualifiedAnswers.Property(EmissionFlow.Graphs.Clones, type, reached, slot, substitution, interner: null) is not null
                    || ConformanceAnswers.Property(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, interner: null) is not { Member: { } answer } filled
                    || ConformanceAnswers.Mapped(type, reached, slot, answer) is not null
                    || AsyncPromotion.IsPromoted(answer.Getter) || AsyncPromotion.IsPromoted(answer.Setter)
                    || !(Differ([(slot.Type, answer.Type)], closing, filled.Source) || MemberAccessibility.Confines(answer, type)
                        || IsNominal(definition, [(slot.Type, answer.Type)], filled.Source)))
                {
                    continue;
                }

                using var closed = TypeNameEmitter.Substituting(closing, abstractSignature: IsNominal(definition, [(slot.Type, answer.Type)], filled.Source));
                var name = $"{TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached)}.{IdentifierSpelling.Of(slot.Name)}";
                Write(name, $"this.{IdentifierSpelling.Of(answer.Name)}", slot.Type, slot.Modifiers, slot.Getter, slot.Setter, written, writer, ref anyEmitted);
            }

            foreach(var slot in definition.IndexersList.Where(slot => !slot.Modifiers.IsStatic && SlotLift.Erased(slot.Type) is null))
            {
                if(ConformanceAnswers.Indexer(slot, substitution, fillers, interner: null) is not { } answer
                    || AsyncPromotion.IsPromoted(answer.Getter) || AsyncPromotion.IsPromoted(answer.Setter)
                    || OverloadNames.Marker(slot) is not null || OverloadNames.Marker(answer) is not null
                    || !(Differ(Positions(slot, answer), closing, ConformanceAnswers.SourceClosing(answer, fillers)) || MemberAccessibility.Confines(answer, type)
                        || IsNominal(definition, Positions(slot, answer), ConformanceAnswers.SourceClosing(answer, fillers))))
                {
                    continue;
                }

                using var closed = TypeNameEmitter.Substituting(closing, abstractSignature: IsNominal(definition, Positions(slot, answer), ConformanceAnswers.SourceClosing(answer, fillers)));
                var name = $"{TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached)}.this[{ParameterEmitter.Emit(slot.ParametersList, diagnostics, isIndexer: true)}]";
                var arguments = string.Join(", ", slot.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)));
                Write(name, $"this[{arguments}]", slot.Type, slot.Modifiers, slot.Getter, slot.Setter, written, writer, ref anyEmitted);
            }
        }
    }

    public static bool Differ(Method slot, Method answer, TypeSubstitution closing, TypeSubstitution inherited)
    {
        return Differ([(slot.ReturnType, answer.ReturnType), .. Paired(slot.ParametersList, answer.ParametersList)],
            SlotSignatures.Closing(slot, answer, closing), inherited);
    }

    public static TypeSubstitution Closing(MemberType conformer, AbstractType definition, TypeSubstitution substitution)
    {
        return substitution.Extend(TypeSlots.Closing(conformer, [definition]));
    }

    public static (Method Slot, TypeSubstitution Substitution)? Qualified(Method answer, IMistType closing)
    {
        return Contract(closing, answer.DeclaringType) is var (definition, substitution)
            && definition.MethodsList.Find(slot => slot.Name == answer.Name && !slot.Modifiers.IsStatic
                && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, answer, substitution, TypeSubstitution.Empty, interner: null)
                && Differ(slot, answer, substitution, TypeSubstitution.Empty)) is { } named
            ? (named, substitution)
            : null;
    }

    public static string? QualifiedType(Property answer, IMistType closing)
    {
        if(Contract(closing, answer.DeclaringType) is not var (definition, substitution)
            || definition.PropertiesList.Find(slot => slot.Name == answer.Name
                && QualifiedAnswers.Implements(slot, answer, substitution, TypeSubstitution.Empty, interner: null)
                && Differ([(slot.Type, answer.Type)], substitution, TypeSubstitution.Empty)) is not { } named)
        {
            return null;
        }

        using var closed = TypeNameEmitter.Substituting(substitution);
        return TypeNameEmitter.Emit(named.Type);
    }

    private static (AbstractType Definition, TypeSubstitution Substitution)? Contract(IMistType closing, MemberType? conformer)
    {
        return SlotLift.Definition(closing) is AbstractType definition && conformer is not null
            ? (definition, Closing(conformer, definition, TypeSubstitution.ForReceiver(closing as ConstructedType)))
            : null;
    }

    private static bool Differ(IReadOnlyList<(IMistType Declared, IMistType Supplied)> positions, TypeSubstitution closing, TypeSubstitution inherited)
    {
        var supplied = positions.Select(position => Spelled(position.Supplied, inherited)).ToList();

        return supplied.Exists(spelling => spelling.Named != spelling.Unnamed)
            && positions.Select(position => Spelled(position.Declared, closing)).Zip(supplied)
                .Any(pair => pair.First.Unnamed == pair.Second.Unnamed && pair.First.Named != pair.Second.Named);
    }

    private static (string Named, string Unnamed) Spelled(IMistType type, TypeSubstitution substitution)
    {
        using var closed = TypeNameEmitter.Substituting(substitution);
        return (TypeNameEmitter.Emit(type), TypeNameEmitter.EmitKeyed(type));
    }

    private static bool IsNominal(AbstractType contract, IReadOnlyList<(IMistType Declared, IMistType Supplied)> positions, TypeSubstitution inherited)
    {
        return positions.Any(position => ConstraintSlotBridgeEmitter.IsProjectedNominally(contract, position.Declared, position.Supplied, inherited));
    }

    private static List<(IMistType Declared, IMistType Supplied)> Positions(Indexer slot, Indexer answer)
    {
        return [(slot.Type, answer.Type), .. Paired(slot.ParametersList, answer.ParametersList)];
    }

    private static IEnumerable<(IMistType Declared, IMistType Supplied)> Paired(IReadOnlyList<Parameter> slot, IReadOnlyList<Parameter> answer)
    {
        return slot.Zip(answer).Select(pair => (pair.First.Type, pair.Second.Type));
    }

    private static void Write(
        string name, string access, IMistType type, MemberModifiers modifiers, PropertyAccessor? getter, PropertyAccessor? setter,
        HashSet<string> written, CSharpWriter writer, ref bool anyEmitted)
    {
        if(!written.Add(name))
        {
            return;
        }

        var get = getter is null ? "" : $"get => {(modifiers.IsRef ? "ref " : "")}{access}; ";
        var set = setter is null ? "" : $"{(setter.IsInit ? "init" : "set")} => {access} = value; ";
        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"{RefKeywords.For(modifiers.IsRef, modifiers.ReturnsReadonlyRef)}{TypeNameEmitter.Emit(type)} {name} {{ {get}{set}}}");
    }
}