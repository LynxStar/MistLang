using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The closing a value held as a value-routed abstract holds, found again at each use (runtime-dependent-values
/// design, <em>Identity by value: unions and abstracts</em>). The abstract is one C# interface for every closing,
/// so it carries no slot value: it declares a hidden test, <c>__Fits</c>, which counts the object's closings a
/// predicate over the slot values admits, and for each slot a hidden read answering that slot of the closing the
/// predicate admits. Each class or struct that implements the abstract answers both for all of its closings,
/// those it inherits included. A use passes the predicate of the closing written where it stands, the predicate
/// a test against a refinement emits: a test passes on exactly one closing (Requirement 11.6), and a read through
/// a value finds the one closing it holds (Requirement 11.2). A slot written with a literal or a dependent
/// parameter is that one value and is read as it.
/// </summary>
internal static class AbstractClosingEmitter
{
    public const string Fits = "__Fits";

    private const string Admits = "__admits";

    public static IReadOnlyList<TypeParameter> Slots(IMistType? definition)
    {
        return definition is AbstractType ? [.. SlotRoutes.ValueRouted(definition).Where(slot => slot.IsDependent && ReferenceEquals(slot.DeclaringType, definition))] : [];
    }

    public static ConstructedType? Closing(IMistType? type)
    {
        return type is not null && BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)) is ConstructedType { Definition: AbstractType definition } closing && Slots(definition).Count > 0
            ? closing
            : null;
    }

    public static string Predicate(IMistType definition)
    {
        return $"{TypeNames.Of("System.Func")}<{string.Join(", ", Slots(definition).Select(SlotRoutes.Keyword))}, bool>";
    }

    public static bool EmitDeclarations(MemberType type, CSharpWriter writer)
    {
        var slots = Slots(type);

        if(slots.Count == 0)
        {
            return false;
        }

        writer.WriteLine($"int {Fits}({Predicate(type)} {Admits});");

        foreach(var slot in slots)
        {
            writer.WriteLine($"{SlotRoutes.Keyword(slot)} {SlotRoutes.Hidden(slot)}({Predicate(type)} {Admits});");
        }

        return true;
    }

    public static bool EmitAnswers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var written = false;

        foreach(var (spelled, definition, closings) in Answered(type))
        {
            var slots = Slots(definition);
            var predicate = Predicate(definition);
            var values = closings.ConvertAll(closing => slots.Select(slot => Value(closing, slot, diagnostics)).ToList());
            var asked = values.ConvertAll(each => $"{Admits}({string.Join(", ", each)})");

            writer.WriteLine($"int {spelled}.{Fits}({predicate} {Admits}) => {string.Join(" + ", asked.Select(each => $"({each} ? 1 : 0)"))};");

            for(var k = 0; k < slots.Count; k++)
            {
                var chosen = values[^1][k];

                for(var i = values.Count - 2; i >= 0; i--)
                {
                    chosen = $"{asked[i]} ? {values[i][k]} : {chosen}";
                }

                writer.WriteLine($"{SlotRoutes.Keyword(slots[k])} {spelled}.{SlotRoutes.Hidden(slots[k])}({predicate} {Admits}) => {chosen};");
            }

            written = true;
        }

        return written;
    }

    public static string Test(ConstructedType closing, string bound, DiagnosticBag? diagnostics, IReadOnlyDictionary<TypeParameter, string>? witnessValues = null)
    {
        return $"{bound}.{Fits}({Admitting(closing, diagnostics, witnessValues)}) == 1";
    }

    public static string? OneValue(ConstructedType closing, TypeParameter slot, DiagnosticBag? diagnostics)
    {
        return SlotRoutes.Argument(closing, slot) is { } argument && TypeNameEmitter.Closed(argument) is LiftedType or TypeParameter { IsDependent: true }
            ? BodyEmitter.SlotValue(argument, diagnostics)
            : null;
    }

    public static string Read(ConstructedType closing, TypeParameter slot, string receiver, DiagnosticBag? diagnostics)
    {
        return OneValue(closing, slot, diagnostics) ?? $"{receiver}.{SlotRoutes.Hidden(slot)}({Admitting(closing, diagnostics)})";
    }

    public static string Admitting(ConstructedType closing, DiagnosticBag? diagnostics, IReadOnlyDictionary<TypeParameter, string>? witnessValues = null)
    {
        var slots = Slots(closing.Definition);
        var names = slots.Select(slot => $"__v{slot.Name}").ToList();
        var conditions = new List<string>();

        for(var k = 0; k < slots.Count; k++)
        {
            var slot = slots[k];
            if(Condition(names[k], slot, SlotRoutes.Argument(closing, slot), diagnostics, witnessValues?.GetValueOrDefault(slot)) is { } condition)
            {
                conditions.Add(conditions.Count == 0 && slots.Count == 1 ? condition : $"({condition})");
            }
        }

        var parameters = names.Count == 1 ? names[0] : $"({string.Join(", ", names)})";
        return $"{parameters} => {(conditions.Count == 0 ? "true" : string.Join(" && ", conditions))}";
    }

    private static string? Condition(string read, TypeParameter slot, IMistType? argument, DiagnosticBag? diagnostics, string? witnessValue)
    {
        return argument is null ? null : TypeNameEmitter.Closed(argument) switch
        {
            CapturedValue when witnessValue is not null => $"{read} == {witnessValue}",
            CapturedValue or RefinementArgument => SlotPredicates.Condition(read, slot, argument),
            UnknownType or UnknownValueType => null,
            var closed => $"{read} == {witnessValue ?? BodyEmitter.SlotValue(closed, diagnostics) ?? EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(argument)}.{slot.Name}", "default")}",
        };
    }

    internal static string Value(ConstructedType closing, TypeParameter slot, DiagnosticBag diagnostics)
    {
        return SlotRoutes.Argument(closing, slot) is { } argument && BodyEmitter.SlotValue(argument, diagnostics) is { } value
            ? value
            : EmissionDiagnostics.Fallback("slot value", $"{TypeDisplay.Mist(closing)}.{slot.Name}", "default");
    }

    internal static IEnumerable<(string Spelled, AbstractType Definition, List<ConstructedType> Closings)> Answered(MemberType type, bool typeRouted = false)
    {
        if(type is not ConcreteType concrete)
        {
            yield break;
        }

        foreach(var definition in Reached(concrete, typeRouted))
        {
            foreach(var group in ConversionClassifier.ClosingsOf(concrete, definition).GroupBy(TypeNameEmitter.Emit, StringComparer.Ordinal))
            {
                yield return (group.Key, definition, group.DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList());
            }
        }
    }

    private static List<AbstractType> Reached(ConcreteType type, bool typeRouted)
    {
        return Reached(type).FindAll(definition => Slots(definition).Count > 0 || (typeRouted && definition.TypeParametersList.Exists(parameter => parameter.IsDependent)));
    }

    internal static List<AbstractType> Reached(ConcreteType type)
    {
        var found = new List<AbstractType>();
        var pending = new Queue<IMistType>(TypeSlots.Reached(type));

        while(pending.TryDequeue(out var next))
        {
            if((next is ConstructedType constructed ? constructed.Definition : next) is not AbstractType definition || found.Contains(definition))
            {
                continue;
            }

            found.Add(definition);

            foreach(var wider in definition.BaseAbstractTypes)
            {
                pending.Enqueue(wider);
            }
        }

        return found;
    }
}