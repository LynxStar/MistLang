using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The witness a writer builds for a type argument (runtime-dependent-values design, <em>Identity by value: a closing as
/// a type argument</em>): a parameter that takes one passes its own on, a carried union or a type mentioning a closing
/// of a value-routed type or a witnessed parameter builds one where it is written, and other types use the shared witness. Its
/// values are the slot values in pre-order, each closing's own slots before the next argument, a witnessed parameter
/// contributing its witness's values where it stands, so two writers that spell one closing differently build equal
/// values. The test and the stamp read every value back from the stored array rather than from where it was written,
/// so a capture's initializer runs once, when the witness is built, however often either is asked.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<IMistType, string>? storedValues;

    internal static string Witness(IMistType argument, DiagnosticBag? diagnostics, Func<CapturedValue, string?>? read = null,
        TypeParameter? slot = null, IMistType? nominal = null)
    {
        return QueriedValues.Named(() => ClosingWitnesses.Of(nominal is null ? TypeNameEmitter.Emit(Unaliased(TypeNameEmitter.Closed(argument))) : TypeNameEmitter.EmitNominal(nominal)),
            () => WrittenWitness(argument, diagnostics, read, slot, nominal))!;
    }

    private static string WrittenWitness(IMistType argument, DiagnosticBag? diagnostics, Func<CapturedValue, string?>? read, TypeParameter? slot, IMistType? nominal)
    {
        using var leaving = SlotReach.OfPassed(argument);
        var closed = Unaliased(TypeNameEmitter.Closed(argument));

        if(closed is TypeParameter parameter && ClosingWitnesses.IsWitnessed(parameter))
        {
            return ClosingWitnesses.Passed(SlotReach.Read(parameter), parameter, slot);
        }

        var spelled = nominal is null ? TypeNameEmitter.Emit(closed) : TypeNameEmitter.EmitNominal(nominal);

        var layout = new WitnessLayout(slot);
        layout.Walk(closed);
        var lengths = layout.Lengths.Count == 0 ? "" : $".At([{string.Join(", ", layout.Lengths.Select(part => LengthRead(part, slot, diagnostics, read)))}])";

        if(!ClosingWitnesses.Carries(closed))
        {
            return $"{ClosingWitnesses.Of(spelled)}.Plain{lengths}";
        }

        using var holding = SlotReach.OfStructWitness(closed, EnclosingType ?? FieldReceiver.Emitting, out var held);
        var (answers, declares) = WitnessAnswers(closed, layout, diagnostics);
        var created = $"new {ClosingWitnesses.Of(spelled)}([{string.Join(", ", WitnessValues(layout, diagnostics, read))}], {answers})";
        created += declares && WitnessDefault(closed, layout, diagnostics) is { } declared ? ClosingWitnesses.Declaring($"__s => {declared}") : "";
        using(var key = SlotReach.OfKey(layout.Parts.Select(part => part.Spread).OfType<TypeParameter>()))
        {
            if(key is not null && WitnessAnswers(closed, layout, diagnostics).Text is var keyed && keyed != answers)
            {
                created += $".Keyed({keyed})";
            }
        }

        return held is null ? created + lengths : $"({held}{created} }}){lengths}";
    }

    internal static string? HandedSlot(TypeParameter parameter, IMistType argument, TypeParameter slot)
    {
        if(!ClosingWitnesses.IsWitnessed(parameter))
        {
            return null;
        }

        var layout = new WitnessLayout();
        using(SlotReach.OfCaller())
        {
            layout.Walk(argument);
        }

        var index = layout.Parts.FindIndex(part => part.Argument is TypeParameter read && ReferenceEquals(TypeParameterReach.Written(read), slot));
        return index < 0 ? null : $"(({SlotRoutes.Keyword(layout.Parts[index].Slot!)}){ClosingWitnesses.Name(parameter)}.Values[{index}])";
    }

    private static IEnumerable<string> WitnessValues(WitnessLayout layout, DiagnosticBag? diagnostics, Func<CapturedValue, string?>? read)
    {
        return layout.Parts.Select(part => part switch
        {
            { Argument: RefinementArgument } => Admitted(part),
            { Slot: { } slot } => $"({SlotRoutes.Keyword(slot)})({ReadValue(part.Argument!, diagnostics, read)})",
            _ => $"..{SlotReach.Read(part.Spread!)}.Values",
        });
    }

    private static (string Text, bool Declares) WitnessAnswers(IMistType closed, WitnessLayout layout, DiagnosticBag? diagnostics)
    {
        var test = WitnessTest(closed, "__v", new WitnessCursor());
        var stamp = WitnessStamp(closed, layout, diagnostics, out var omitsDefault);
        var modifier = LambdaModifier(layout, test);

        var present = OptionalUnion.InnerType(closed) ?? closed;
        var entry = !HeldUnions.Reenters ? null
            : UnknownUnions.Carrier(present) is { } union ? WitnessEntry(union, "__v", new WitnessCursor())
            : TypeNameEmitter.HasView(present) ? $"__v is {TypeNameEmitter.EmitView((ConstructedType)Unaliased(present))} ? (object){Unboxed(present, "__v", erasing: false)} : __v" : null;
        var enter = entry is null ? "" : $", {modifier}(__v, __s) => {entry}";
        return ($"{modifier}(__v, __s) => {test}, {stamp ?? "null"}{enter}", stamp is null || omitsDefault);
    }

    internal static string? ValuelessWitness(UnionType union)
    {
        using var key = SlotReach.OfKey([]);
        var layout = new WitnessLayout();
        layout.Walk(union);
        return layout.Parts.Count == 0 && layout.Lengths.Count == 0 ? Witness(union, null) : null;
    }

    private static string LengthRead(WitnessPart part, TypeParameter? slot, DiagnosticBag? diagnostics, Func<CapturedValue, string?>? read)
    {
        return part switch
        {
            { Spread: { } spread } => $"..{AbsentClosings.Within(part.Path, $"{ClosingWitnesses.Passed(SlotReach.Read(spread), spread, slot)}.Lengths", part.IsAbsent)}",
            { IsAbsent: true } => AbsentClosings.Place(part.Path),
            { Argument: CapturedValue or LiftedType or TypeParameter } => $"({SlotRoutes.Keyword(part.Slot!)})({ReadValue(part.Argument, diagnostics, read)})",
            _ => Admitted(part),
        };
    }

    private static string Admitted(WitnessPart part)
    {
        return SymbolDisplay.FormatLiteral(SlotPredicates.Values(part.Slot!, part.Argument!) is { } admitted
            ? string.Join(" ", admitted.Intervals.Select(interval => $"{interval.Low}..{interval.High}"))
            : TypeDisplay.Mist(part.Argument!), quote: true);
    }

    internal static bool WitnessAsked(IMistType tested)
    {
        return Unaliased(TypeNameEmitter.Closed(tested)) switch
        {
            TypeParameter parameter => ClosingWitnesses.IsWitnessed(parameter),
            ConstructedType constructed when !SlotSensitivity.IsContainer(constructed) => AskedWitnesses(constructed).Any(),
            TupleType tuple => tuple.ElementTypes.Any(WitnessAsked),
            NamedTupleType named => named.ElementTypes.Any(WitnessAsked),
            _ => false,
        };
    }

    private static bool EmitWitnessMembership(TypeTestPattern test, List<HoistedTest>? hoisted, CSharpWriter writer)
    {
        if(hoisted is null || test is not { Binding: null, Refinement: null }
            || Unaliased(TypeNameEmitter.Closed(test.NarrowedType)) is not TypeParameter parameter
            || !ClosingWitnesses.IsWitnessed(parameter) || !Compared(parameter))
        {
            return false;
        }

        var value = TemporaryName();
        writer.Append($"var {value}");
        hoisted.Add(new HoistedTest($"{SlotReach.Read(parameter)}.Is({UnknownUnions.WithVoid(value, matchedSubject, parameter)})"));
        return true;
    }

    internal static List<string> WitnessComparisons(IMistType tested, string bound, DiagnosticBag? diagnostics = null)
    {
        var comparisons = new List<string>();

        switch(Unaliased(TypeNameEmitter.Closed(tested)))
        {
            case TypeParameter parameter when ClosingWitnesses.IsWitnessed(parameter):
                comparisons.Add($"{SlotReach.Read(parameter)}.Is({bound})");
                break;

            case ConstructedType constructed when !SlotSensitivity.IsContainer(constructed):
                comparisons.AddRange(AskedWitnesses(constructed).Select(asked => ClosingWitnesses.HoldsLengths
                    ? $"{bound}.{ClosingWitnesses.Name(asked.Slot)}.Same({Witness(asked.Argument, diagnostics, slot: asked.Slot)}.Values)"
                    : $"{bound}.{ClosingWitnesses.Name(asked.Slot)}.Equals({Witness(asked.Argument, diagnostics, slot: asked.Slot)})"));
                break;

            case TupleType tuple:
                for(var i = 0; i < tuple.ElementTypes.Count; i++)
                {
                    comparisons.AddRange(WitnessComparisons(tuple.ElementTypes[i], $"{bound}.Item{i + 1}", diagnostics));
                }

                break;

            case NamedTupleType named:
                for(var i = 0; i < named.ElementTypes.Count; i++)
                {
                    comparisons.AddRange(WitnessComparisons(named.ElementTypes[i], $"{bound}.Item{i + 1}", diagnostics));
                }

                break;
        }

        return comparisons;
    }

    private static IEnumerable<(TypeParameter Slot, IMistType Argument)> AskedWitnesses(ConstructedType constructed)
    {
        for(var level = constructed; level is not null; level = level.Enclosing)
        {
            for(var i = 0; level.Definition is IHasTypeParameters generic && i < level.TypeArguments.Count && i < generic.TypeParametersList.Count; i++)
            {
                var slot = generic.TypeParametersList[i];

                if(!slot.IsDependent && ClosingWitnesses.IsWitnessed(slot) && SlotSensitivity.Parameters(level.TypeArguments[i]).Any(ClosingWitnesses.IsWitnessed))
                {
                    yield return (slot, level.TypeArguments[i]);
                }
            }
        }
    }

    private static bool ConsumedByWitness(IMistType type, SlotCapture capture)
    {
        return WitnessConsumes(type, capture)
            || (KeptLocal(capture) is null && Unaliased(TypeNameEmitter.Closed(type)) is ConstructedType constructed
                && FactoredCaptures(constructed).Any(captured => ReferenceEquals(captured.Capture, capture)));
    }

    internal static List<string> FactorySlots(IMistType product, string? receiver)
    {
        var closed = Unaliased(TypeNameEmitter.Closed(product));

        return SlotRoutes.ValueRouted(closed).Select(slot =>
        {
            var argument = SlotRoutes.Argument(SlotRoutes.Closing(closed), slot) ?? slot;

            if(argument is TypeParameter carried && receiver is not null && SlotRoutes.IsValueRouted(carried))
            {
                return $"{receiver}.{SlotRoutes.Hidden(carried)}";
            }

            return ReadValue(argument, EmissionDiagnostics.Ambient, FactoryCapture);
        }).ToList();
    }

    private static string? FactoryCapture(CapturedValue captured)
    {
        return StoredValue(captured) ?? evaluated?.GetValueOrDefault(captured.Capture) ?? KeptLocal(captured.Capture);
    }

    internal static List<string> FactoryWitnesses(IMistType product)
    {
        using var leaving = SlotReach.OfPassed(product);
        return Unaliased(TypeNameEmitter.Closed(product)) is ConstructedType constructed
            ? [.. ClosingWitnesses.Stored(constructed.Definition).Select(parameter => Witness(WitnessArgument(constructed, parameter), null, FactoryCapture, parameter))]
            : [.. ClosingWitnesses.Stored(product).Select(SlotReach.Read)];
    }

    private static bool WitnessConsumes(IMistType type, SlotCapture capture)
    {
        return Unaliased(TypeNameEmitter.Closed(type)) is ConstructedType constructed
            && ClosingWitnesses.Stored(constructed.Definition).Any(parameter =>
                WitnessCaptures(WitnessArgument(constructed, parameter)).Any(captured => ReferenceEquals(captured.Capture, capture)));
    }

    private static IEnumerable<SlotCapture> ReadTwice(IMistType type)
    {
        return Unaliased(TypeNameEmitter.Closed(type)) is ConstructedType constructed
            ? FactoredCaptures(constructed).GroupBy(captured => captured.Capture).Where(reads =>
                reads.Skip(1).Any() || ConsumedByClosing(constructed, reads.Key) || WitnessConsumes(constructed, reads.Key)).Select(reads => reads.Key)
            : [];
    }

    private static IEnumerable<CapturedValue> FactoredCaptures(ConstructedType closing)
    {
        if(Defaultability.DeclarationOf(closing) is not { } declaration)
        {
            return [];
        }

        var substitution = TypeSubstitution.ForReceiver(closing);
        return ConstructorWitnesses.Stored(declaration).Where(witness => ClosingWitnesses.IsFactored(witness.Parameter))
            .SelectMany(witness => ProductCaptures(substitution.Apply(witness.Parameter, interner: null)));
    }

    private static IEnumerable<CapturedValue> ProductCaptures(IMistType product)
    {
        return Unaliased(TypeNameEmitter.Closed(product)) is ConstructedType constructed
            ? SlotRoutes.ValueRouted(constructed.Definition).Select(slot => SlotRoutes.Argument(constructed, slot)).OfType<CapturedValue>()
                .Concat(ClosingWitnesses.Stored(constructed.Definition).SelectMany(parameter => WitnessCaptures(WitnessArgument(constructed, parameter))))
                .Concat(FactoredCaptures(constructed))
            : [];
    }

    private static IEnumerable<CapturedValue> FactoredCallCaptures(IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> parameters)
    {
        if(!parameters.Any(ClosingWitnesses.IsFactored))
        {
            return [];
        }

        var substitution = TypeSubstitution.ForParameters(parameters, arguments);
        return ConstructorWitnesses.Of(parameters).Where(witness => ClosingWitnesses.IsFactored(witness.Parameter))
            .SelectMany(witness => ProductCaptures(substitution.Apply(witness.Parameter, interner: null)));
    }

    private static string ReadValue(IMistType argument, DiagnosticBag? diagnostics, Func<CapturedValue, string?>? read)
    {
        if(argument is CapturedValue captured && read?.Invoke(captured) is { } overridden)
        {
            return QueriedValues.Captured(captured.Capture, Keyword(captured.Capture), overridden);
        }

        return SlotValue(argument, diagnostics) ?? EmissionDiagnostics.Fallback("witness value", TypeDisplay.Mist(argument), "default");
    }

    private static string WitnessTest(IMistType type, string value, WitnessCursor cursor, bool unionMember = false)
    {
        var closed = Unaliased(TypeNameEmitter.Closed(type));

        switch(SlotSensitivity.WithEnclosing(closed))
        {
            case var nested when SlotSensitivity.CapturesEnclosing(nested):
                return ConstructedTest(SlotRoutes.Closing(nested)!, value, cursor, unionMember, captured: true);

            case TypeParameter parameter when ClosingWitnesses.IsWitnessed(parameter):
                cursor.Spread(parameter);
                return $"{SlotReach.Read(parameter)}.Is({value})";

            case ConstructedType sized when unionMember && LengthErasure.RuntimeLength(sized) is { } length:
                cursor.Skip(sized.TypeArguments[0]);
                return WitnessLengthTest(sized, length.Slot, length.Argument, value, cursor);

            case ConstructedType constructed when !SlotSensitivity.IsContainer(constructed) && ClosingWitnesses.Carries(constructed):
                return ConstructedTest(constructed, value, cursor, unionMember);

            case ITupleType tuple when ClosingWitnesses.Carries(closed) || (unionMember && TestsRuntimeLength(tuple)):
                var elements = tuple.ElementTypes;
                var bound = $"__w{cursor.Next()}";
                var spelled = ValueTupleNesting.Spelled([.. elements.Select(TypeNameEmitter.Emit)]);
                var parts = elements.Select((element, i) => WitnessTest(element, $"{bound}.{ValueTupleNesting.Path(i)}", cursor, unionMember)).ToList();
                return $"({value} is {spelled} {bound} && {string.Join(" && ", parts)})";

            case UnionType when OptionalUnion.InnerType(closed) is { } inner && (unionMember || ClosingWitnesses.Carries(inner)):
                return $"({value} is null || {WitnessTest(inner, value, cursor, unionMember)})";

            case UnionType union when !OptionalUnion.IsOptional(union):
                return UnionWitnessTest(union, value, cursor);

            default:
                cursor.Skip(closed, unionMember);
                if(OptionalUnion.IsVoid(closed))
                {
                    return $"{value} is {TypeNames.Of("Standard.Void")}";
                }

                var spelledType = unionMember ? ErasedShape.Tested(closed) : TypeNameEmitter.EmitAsPatternType(closed);
                return $"{value} is {spelledType}";
        }
    }

    private static bool TestsRuntimeLength(IMistType type)
    {
        return Unaliased(TypeNameEmitter.Closed(type)) switch
        {
            ConstructedType sized => LengthErasure.RuntimeLength(sized) is not null,
            ITupleType tuple => tuple.ElementTypes.Any(TestsRuntimeLength),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => TestsRuntimeLength(inner),
            _ => false,
        };
    }

    private static string WitnessLengthTest(ConstructedType sized, TypeParameter slot, IMistType argument, string value, WitnessCursor cursor)
    {
        var bound = $"__w{cursor.Next()}";
        var read = $"{bound}.Length";
        var pattern = $"{value} is {TypeNameEmitter.EmitAsPatternType(sized)}";
        if(argument is RefinementArgument)
        {
            return SlotPredicates.Condition(read, slot, argument) is { } condition ? $"({pattern} {bound} && {condition})" : pattern;
        }

        var stored = $"({SlotRoutes.Keyword(slot)})__s[{cursor.Offset}]";
        cursor.Value();
        return $"({pattern} {bound} && {read} == {stored})";
    }

    private static string UnionWitnessTest(UnionType union, string value, WitnessCursor cursor)
    {
        var carrier = TypeNameEmitter.Emit(union);
        var boxed = $"__w{cursor.Next()}";
        var payload = $"__w{cursor.Next()}";
        var alternatives = union.Constituents.Select(constituent => UnionAlternativeTest(constituent, payload, cursor));
        return $"(({value} is {carrier} {boxed} ? {boxed}.Payload : {value}) is var {payload} && ({string.Join(" || ", alternatives)}))";
    }

    private static string WitnessEntry(UnionType union, string value, WitnessCursor cursor)
    {
        var carrier = TypeNameEmitter.Emit(union);
        var entries = union.Constituents.Select(constituent =>
        {
            var test = UnionAlternativeTest(constituent, value, cursor);
            var held = TypeNameEmitter.HasView(constituent) ? Unboxed(constituent, value, erasing: true) : $"({TypeNameEmitter.EmitErased(constituent)}){value}";
            return $"{test} ? (object){(UnionEntry.Factory(constituent, union) is { } factory ? $"{factory}({held})" : $"(({carrier})({held}))")} : ";
        });
        return $"{value} is {carrier} ? {value} : {string.Concat(entries)}{value}";
    }

    private static string UnionAlternativeTest(IMistType type, string value, WitnessCursor cursor)
    {
        var closed = TypeNameEmitter.Closed(type);
        if(closed is TypeAlias { AliasedType: { } aliased })
        {
            return UnionAlternativeTest(aliased, value, cursor);
        }

        if(closed is RefinedType refined)
        {
            var tested = new TypeTestPattern(refined.PredicateNode, refined, binding: null, refinement: refined.Predicate);
            return RenderPatternCondition(tested, value, EmissionDiagnostics.Ambient ?? new DiagnosticBag());
        }

        return WitnessTest(closed, value, cursor, unionMember: true);
    }

    private static string ConstructedTest(ConstructedType constructed, string value, WitnessCursor cursor, bool unionMember, bool captured = false)
    {
        var bound = $"__w{cursor.Next()}";
        var viewed = TypeNameEmitter.HasView(constructed);
        var checks = new List<string> { $"{value} is {(viewed ? TypeNameEmitter.EmitView(constructed) : TypeNameEmitter.Emit(constructed))} {bound}" };
        var carried = SlotRoutes.Carried(constructed.Definition);
        var abstractSlots = AbstractClosingEmitter.Slots(constructed.Definition);
        var abstractValues = abstractSlots.Count == 0 ? null : new Dictionary<TypeParameter, string>();

        for(var level = constructed; level is not null; level = level.Enclosing)
        {
            var generic = level.Definition as IHasTypeParameters;

            for(var i = 0; i < level.TypeArguments.Count; i++)
            {
                var slot = generic is not null && i < generic.TypeParametersList.Count ? generic.TypeParametersList[i] : null;
                var argument = level.TypeArguments[i];

                if(slot is null || !carried.Any(each => ReferenceEquals(each, slot)))
                {
                    if(!captured)
                    {
                        cursor.Skip(argument);
                    }
                }
                else if(SlotRoutes.IsValueRouted(slot))
                {
                    var closed = TypeNameEmitter.Closed(argument);
                    var read = $"{bound}.{SlotRoutes.Hidden(slot)}";
                    var stored = captured ? ReadValue(argument, EmissionDiagnostics.Ambient, read: null) : $"({SlotRoutes.Keyword(slot)})__s[{cursor.Offset}]";

                    if(abstractValues is not null && abstractSlots.Contains(slot))
                    {
                        if(unionMember || closed is not CapturedValue)
                        {
                            abstractValues.Add(slot, stored);
                        }
                    }
                    else if(unionMember && closed is CapturedValue)
                    {
                        checks.Add($"object.Equals({read}, __s[{cursor.Offset}])");
                    }
                    else if(!SlotPredicates.Refines(slot, closed))
                    {
                        checks.Add($"{read} == {stored}");
                    }
                    else if(SlotPredicates.Condition(read, slot, closed) is { } condition)
                    {
                        checks.Add(condition);
                    }

                    if(!captured)
                    {
                        cursor.Value();
                    }
                }
                else
                {
                    checks.Add($"{(viewed ? Reencoding(bound, constructed) : bound)}.{ClosingWitnesses.Name(slot)}.Same([{string.Join(", ", captured ? CapturedReads(argument) : NestedReads(argument, cursor))}])");
                }
            }
        }

        if(abstractValues is not null)
        {
            checks.Add(AbstractClosingEmitter.Test(constructed, bound, EmissionDiagnostics.Ambient, abstractValues));
        }

        return $"({string.Join(" && ", checks)})";
    }

    private static IEnumerable<string> CapturedReads(IMistType argument)
    {
        var nested = new WitnessLayout();
        nested.Walk(argument);
        return WitnessValues(nested, EmissionDiagnostics.Ambient, read: null);
    }

    private static List<string> NestedReads(IMistType argument, WitnessCursor cursor)
    {
        var nested = new WitnessLayout();
        nested.Walk(argument);
        var reads = new List<string>();

        foreach(var part in nested.Parts)
        {
            if(part.Slot is not null)
            {
                reads.Add($"__s[{cursor.Offset}]");
                cursor.Value();
            }
            else
            {
                reads.Add($"..{SlotReach.Read(part.Spread!)}.Values");
                cursor.Spread(part.Spread!);
            }
        }

        return reads;
    }

    private static string? WitnessStamp(IMistType type, WitnessLayout layout, DiagnosticBag? diagnostics, out bool omitsDefault)
    {
        var omits = false;
        var zeroed = StructStamp.KeepsWitnessInStatics(type) || StructStamp.KeepsSlotInStatics(type);
        var unstamped = (!zeroed && StructStamp.HeldByValue(type) is null) || layout.Parts.Any(part => part.Argument is RefinementArgument);
        var written = unstamped ? null : ReadingStored(layout, () =>
        {
            var stamp = zeroed ? StructStamp.OfStatics(type, diagnostics ?? new DiagnosticBag()) : StructStamp.OfWitness(type, diagnostics ?? new DiagnosticBag(), out omits);
            return $"{LambdaModifier(layout, stamp ?? "")}__s => {stamp}";
        });
        omitsDefault = zeroed || omits;
        return written;
    }

    private static string? WitnessDefault(IMistType type, WitnessLayout layout, DiagnosticBag? diagnostics)
    {
        return !DeclaresDefault(type) ? null : ReadingStored(layout, () => StructStamp.Of(type, diagnostics ?? new DiagnosticBag()) ?? StorageStamping.Declared(type));
    }

    private static bool DeclaresDefault(IMistType type)
    {
        return Stampability.IsStampable(type)
            && (StampRepresentation.SuppliesWitnessed(type) || !(DeclaredZero.Holds(type) || StampRepresentation.KeepsFactory(type)));
    }

    private static string? ReadingStored(WitnessLayout layout, Func<string?> build)
    {
        var enclosing = storedValues;
        storedValues = new Dictionary<IMistType, string>(ReferenceEqualityComparer.Instance);
        var cursor = new WitnessCursor();

        try
        {
            foreach(var part in layout.Parts)
            {
                if(part.Slot is { } slot)
                {
                    _ = storedValues.TryAdd(part.Argument!, $"(({SlotRoutes.Keyword(slot)})__s[{cursor.Offset}])");
                    cursor.Value();
                }
                else
                {
                    cursor.Spread(part.Spread!);
                }
            }

            return build();
        }
        finally
        {
            storedValues = enclosing;
        }
    }

    private static string LambdaModifier(WitnessLayout layout, string body)
    {
        return layout.Captures || layout.Parts.Any(part => part.Spread is not null) || body.Contains("__closing_", StringComparison.Ordinal)
            || body.Contains("__default_", StringComparison.Ordinal) || body.Contains("__construct_", StringComparison.Ordinal) ? "" : "static ";
    }

    private static string? StoredValue(IMistType argument)
    {
        return storedValues?.GetValueOrDefault(argument);
    }

    private sealed record WitnessPart(TypeParameter? Slot, IMistType? Argument, TypeParameter? Spread, string Path = "", bool IsAbsent = false);

    private sealed class WitnessLayout(TypeParameter? slot = null)
    {
        private readonly bool places = slot is null ? ClosingWitnesses.HoldsAbsences : ClosingWitnesses.Places(slot);

        private readonly HashSet<IMistType> active = new(ReferenceEqualityComparer.Instance);

        public List<WitnessPart> Parts { get; } = [];

        public List<WitnessPart> Lengths { get; } = [];

        public bool Captures { get; private set; }

        public void Walk(IMistType type, bool unionMember = false, string path = "", bool isAbsent = false)
        {
            var closed = Unaliased(TypeNameEmitter.Closed(type));

            switch(SlotSensitivity.WithEnclosing(closed))
            {
                case TypeParameter parameter when ClosingWitnesses.IsWitnessed(parameter):
                    Parts.Add(new WitnessPart(null, null, parameter));
                    if(ClosingWitnesses.HoldsLengths)
                    {
                        Lengths.Add(Parts[^1] with { Path = path, IsAbsent = isAbsent });
                    }

                    break;

                case ConstructedType constructed:
                    var generic = constructed.Definition as IHasTypeParameters;

                    for(var i = 0; i < constructed.TypeArguments.Count; i++)
                    {
                        if(generic is not null && i < generic.TypeParametersList.Count && SlotRoutes.IsValueRouted(generic.TypeParametersList[i]))
                        {
                            Parts.Add(new WitnessPart(generic.TypeParametersList[i], constructed.TypeArguments[i], null));
                        }
                        else
                        {
                            Walk(constructed.TypeArguments[i], path: Inside(path, i));
                        }
                    }

                    if(unionMember && LengthErasure.RuntimeLength(constructed) is { Argument: CapturedValue or TypeParameter } length)
                    {
                        Parts.Add(new WitnessPart(length.Slot, length.Argument, null));
                    }
                    else if(ClosingWitnesses.HoldsLengths && LengthErasure.IsLengthIndexed(constructed))
                    {
                        Lengths.Add(new WitnessPart(generic!.TypeParametersList[1], constructed.TypeArguments[1], null));
                    }

                    if(constructed.Enclosing is { } enclosing)
                    {
                        Walk(enclosing, path: Inside(path, -1));
                    }

                    break;

                default:
                    if(!active.Add(closed))
                    {
                        return;
                    }

                    Captures |= SlotSensitivity.CapturesEnclosing(closed);
                    var testsPayload = unionMember || (closed is UnionType && !OptionalUnion.IsOptional(closed));
                    var erased = places && AbsentClosings.IsErased(closed);
                    var passed = erased && Unaliased(OptionalUnion.InnerType(closed)!) is TypeParameter inner && ClosingWitnesses.IsWitnessed(inner);

                    if(erased && !passed)
                    {
                        Lengths.Add(new WitnessPart(null, null, null, path, IsAbsent: true));
                    }

                    foreach(var (i, part) in WitnessParts(closed).Index())
                    {
                        Walk(part, testsPayload, OptionalUnion.IsOptional(closed) ? path : Inside(path, i), passed);
                    }

                    _ = active.Remove(closed);
                    break;
            }
        }

        private string Inside(string path, int position)
        {
            return places ? $"{path}{position}." : "";
        }
    }

    private static IEnumerable<IMistType> WitnessParts(IMistType type)
    {
        return type switch
        {
            UnionType union => union.Constituents,
            NamedTupleType named => named.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            FunctionType function => function.ParameterTypes.Append(function.ReturnType),
            _ => [],
        };
    }

    private sealed class WitnessCursor
    {
        private readonly StringBuilder spreads = new();
        private int values;
        private int bindings;

        public string Offset => spreads.Length == 0 ? $"{values}" : $"{values}{spreads}";

        public void Value()
        {
            values++;
        }

        public void Spread(TypeParameter parameter)
        {
            _ = spreads.Append($" + {SlotReach.Read(parameter)}.Values.Length");
        }

        public void Skip(IMistType type, bool unionMember = false)
        {
            var layout = new WitnessLayout();
            layout.Walk(type, unionMember);

            foreach(var part in layout.Parts)
            {
                if(part.Slot is not null)
                {
                    Value();
                }
                else
                {
                    Spread(part.Spread!);
                }
            }
        }

        public int Next()
        {
            return ++bindings;
        }
    }
}