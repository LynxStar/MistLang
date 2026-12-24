using System.Globalization;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The C# type argument a value-routed struct takes for each of its own slots: a carrier of the refinement the closing
/// is written with, whose value is the refinement's anchor (runtime-dependent-values design, <em>The value route</em>).
/// Each refinement is its own C# type, so a CLR generic hands back only a value of that refinement, and the slot is
/// stored relative to the anchor, so the all-zero struct .NET hands back reads the anchor, which lies inside the
/// refinement. A literal closing is the one-member refinement, whose carrier is the literal's own. The anchor is the
/// member nearest zero, so a refinement holding zero stores the value as it is.
/// </summary>
internal sealed class SlotAnchors : IDisposable
{
    public const string Stored = "ǀ";

    [ThreadStatic]
    private static SlotAnchors? current;

    private readonly HashSet<string> declared;
    private readonly SortedDictionary<string, (DependentKind Kind, object Value)> needed = new(StringComparer.Ordinal);
    private readonly SlotAnchors? previous;

    private SlotAnchors(IEnumerable<string> declared, SlotAnchors? previous)
    {
        this.declared = new HashSet<string>(declared, StringComparer.Ordinal);
        this.previous = previous;
    }

    public static IDisposable Enter(IEnumerable<string> declared)
    {
        current = new SlotAnchors(declared, current);
        return current;
    }

    public void Dispose()
    {
        current = previous;
    }

    public const string Reencode = "\u01C0As";

    public static IReadOnlyList<TypeParameter> Own(MemberType type)
    {
        return type is StructType ? [.. type.TypeParametersList.Where(SlotRoutes.IsAnchored)] : [];
    }

    public static bool Viewed(MemberType type)
    {
        return type is StructType { IsRef: false } and ({ BaseType: null } or { DeclaringType: not null }) && Own(type) is { Count: > 0 } own
            && own.Count == SlotRoutes.ValueRouted(type.TypeParametersList).Count;
    }

    public static IEnumerable<TypeParameter> Enclosing(MemberType type)
    {
        return SlotRoutes.ValueRouted(type).Where(slot => !ReferenceEquals(slot.DeclaringType, type));
    }

    public static bool DeclaresView(MemberType type)
    {
        var instance = UnionSpecialization.Current();
        return Viewed(type) && (instance is null || IsWithin(type, instance.Definition));
    }

    private static bool IsWithin(MistType? type, IMistType container)
    {
        return type is not null && (ReferenceEquals(type, container) || IsWithin(type.DeclaringType, container));
    }

    public static string ViewName(MemberType type)
    {
        return $"{TypeEmitter.CleanName(type)}{ViewSuffix(type)}";
    }

    public static string ViewSuffix(IMistType type)
    {
        return type is MemberType member && Own(member) is { Count: > 1 } own ? $"{Stored}{own.Count}" : Stored;
    }

    public static IReadOnlyList<TypeParameter> Ordinary(MemberType type)
    {
        return [.. TypeEmitter.Parameters(type).Where(parameter => !SlotRoutes.IsAnchored(parameter) || !ReferenceEquals(parameter.DeclaringType, type))];
    }

    public static string ViewDeclared(MemberType type)
    {
        var ordinary = Ordinary(type);
        return ordinary.Count == 0 ? ViewName(type) : $"{ViewName(type)}<{string.Join(", ", ordinary.Select(DependentCarrierNames.Parameter))}>";
    }

    public static IReadOnlyList<string> Carriers(ConstructedType closing)
    {
        var whole = Whole(closing);
        return [.. Own((MemberType)closing.Definition).Select(slot => whole ? Canonical(slot) : Carrier(slot, SlotRoutes.Argument(closing, slot) ?? slot))];
    }

    public static string TargetParameter(TypeParameter slot)
    {
        return $"{DependentCarrierNames.Parameter(slot)}{Stored}";
    }

    public static string Retargeted(MemberType type)
    {
        var parameters = TypeEmitter.Parameters(type).Select(parameter => SlotRoutes.IsAnchored(parameter) && ReferenceEquals(parameter.DeclaringType, type)
            ? TargetParameter(parameter)
            : DependentCarrierNames.Parameter(parameter));

        return $"{TypeEmitter.CleanName(type)}<{string.Join(", ", parameters)}>";
    }

    public static IReadOnlyList<string>? Reencoding(IMistType? source, IMistType? target)
    {
        if(source is null || target is null
            || Unaliased(TypeNameEmitter.Closed(source)) is not ConstructedType { Definition: StructType definition } from
            || Unaliased(TypeNameEmitter.Closed(target)) is not ConstructedType to
            || !ReferenceEquals(to.Definition, definition)
            || Own(definition) is not { Count: > 0 } own
            || TypeNameEmitter.Emit(from) == TypeNameEmitter.Emit(to))
        {
            return null;
        }

        return [.. own.Select(slot => Carrier(slot, SlotRoutes.Argument(to, slot) ?? slot))];
    }

    public static IEnumerable<(string Field, IReadOnlyList<string> Carriers)> NestedFields(MemberType type, DiagnosticBag diagnostics)
    {
        if(type is not StructType definition)
        {
            yield break;
        }

        foreach(var field in new StructFlattener(diagnostics).Flatten(definition).Fields.Where(field => !field.Field.Modifiers.IsStatic))
        {
            if(NestedCarriers(field.Type, type) is { } carriers)
            {
                yield return (IdentifierSpelling.Of(field.Name), carriers);
            }
        }
    }

    public static IEnumerable<(Property Property, IMistType Type, IReadOnlyList<string> Carriers)> NestedProperties(MemberType type, DiagnosticBag diagnostics)
    {
        if(type is not StructType definition)
        {
            yield break;
        }

        var flattened = new StructFlattener(diagnostics).Flatten(definition);

        foreach(var property in flattened.Properties.Where(property => !property.Modifiers.IsIntrinsic && StructAncestorFactory.HoldsState(property)))
        {
            var stored = TypeSubstitution.ForPath(receiver: null, flattened.PropertyPaths.GetValueOrDefault(property) ?? [], interner: null)
                .Apply(property.Type, interner: null);

            if(NestedCarriers(stored, type) is { } carriers)
            {
                yield return (property, stored, carriers);
            }
        }
    }

    private static IReadOnlyList<string>? NestedCarriers(IMistType stored, MemberType type)
    {
        if(Unaliased(stored) is not ConstructedType { Definition: StructType inner } closing
            || Own(inner) is not { Count: > 0 } slots
            || !slots.Any(slot => SlotRoutes.Argument(closing, slot) is TypeParameter parameter && OwnedBy(parameter, type)))
        {
            return null;
        }

        return [.. slots.Select(slot => SlotRoutes.Argument(closing, slot) is TypeParameter parameter && OwnedBy(parameter, type)
            ? TargetParameter(parameter)
            : Carrier(slot, SlotRoutes.Argument(closing, slot) ?? slot))];
    }

    private static bool OwnedBy(TypeParameter parameter, MemberType type)
    {
        return SlotRoutes.IsAnchored(parameter) && ReferenceEquals(parameter.DeclaringType, type);
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }

    public static void Declare(string name)
    {
        _ = current?.declared.Add(name);
    }

    public static string Field(TypeParameter slot)
    {
        return $"{SlotRoutes.Hidden(slot)}{Stored}";
    }

    public static string Carrier(TypeParameter slot, IMistType argument, bool deferred = true)
    {
        switch(argument)
        {
            case LiftedType lifted when DependentDomains.KindOfValue(lifted.Value) is { } kind && DependentCarrierNames.Carrier(lifted.Value) is { } name:
                Need(name, kind, lifted.Value);
                return deferred ? TypeNames.Of("", name) : name;

            case TypeParameter { IsDependent: true } parameter when !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter):
                return DependentCarrierNames.Parameter(parameter);

            case CapturedValue { Capture.Initializer: MemberAccessExpression access } when InstanceSlotReads.Through(access) is var (closing, read):
                return !SlotRoutes.IsValueRouted(read) || SlotRoutes.IsAnchored(read)
                    ? Carrier(slot, closing.TypeArguments[read.Ordinal], deferred)
                    : Canonical(slot, deferred);

            case CapturedValue:
                return Of(slot, SlotPredicates.Values(slot, argument) ?? Missing(argument), deferred);

            case RefinementArgument:
                return Of(slot, SlotPredicates.Values(slot, argument) ?? IntegralSet.Everything, deferred);

            default:
                return Canonical(slot, deferred);
        }
    }

    public static bool Whole(ConstructedType constructed)
    {
        return constructed.Definition is StructType definition && Own(definition) is { Count: > 1 } own
            && own.Any(slot => slot.Ordinal < constructed.TypeArguments.Count && SpelledWhole(constructed.TypeArguments[slot.Ordinal]));
    }

    private static bool SpelledWhole(IMistType argument)
    {
        return argument switch
        {
            TypeParameter { IsDependent: true } parameter => SlotRoutes.IsValueRouted(parameter) && !SlotRoutes.IsAnchored(parameter),
            CapturedValue { Capture.Initializer: MemberAccessExpression access } when InstanceSlotReads.Through(access) is var (closing, read) =>
                SlotRoutes.IsValueRouted(read) && (!SlotRoutes.IsAnchored(read) || SpelledWhole(closing.TypeArguments[read.Ordinal])),
            _ => false,
        };
    }

    public static string Canonical(TypeParameter slot)
    {
        return Canonical(slot, deferred: true);
    }

    public static string Canonical(TypeParameter slot, bool deferred)
    {
        return Of(slot, IntegralSet.Everything, deferred);
    }

    public static string Canonical(MemberType type)
    {
        var parameters = TypeEmitter.Parameters(type).Select(parameter => SlotRoutes.IsAnchored(parameter) && ReferenceEquals(parameter.DeclaringType, type)
            ? Canonical(parameter)
            : DependentCarrierNames.Parameter(parameter));

        return $"{TypeEmitter.CleanName(type)}<{string.Join(", ", parameters)}>";
    }

    public static string Decode(TypeParameter slot, string stored)
    {
        var anchor = $"{DependentCarrierNames.Parameter(slot)}.Value";

        return Kind(slot) switch
        {
            DependentKind.Bool => $"({stored} ^ {anchor})",
            DependentKind.Char => $"unchecked((char)({stored} + {anchor}))",
            _ => $"unchecked(({SlotRoutes.Keyword(slot)})({stored} + ({SlotRoutes.Keyword(slot)}){anchor}))",
        };
    }

    public static string Encode(TypeParameter slot, string value, string carrier)
    {
        var anchor = $"{carrier}.Value";

        return Kind(slot) switch
        {
            DependentKind.Bool => $"({value} ^ {anchor})",
            DependentKind.Char => $"unchecked((char)({value} - {anchor}))",
            _ => $"unchecked(({SlotRoutes.Keyword(slot)})({value} - ({SlotRoutes.Keyword(slot)}){anchor}))",
        };
    }

    public static bool Used => current is { } anchors && anchors.needed.Keys.Any(name => !anchors.declared.Contains(name));

    public static void Emit(CSharpWriter writer)
    {
        if(current is not { } anchors)
        {
            return;
        }

        foreach(var (name, carrier) in anchors.needed.Where(entry => !anchors.declared.Contains(entry.Key)))
        {
            writer.WriteLine(
                $"public readonly struct {name} : {DependentCarrierNames.Witness(carrier.Kind)} "
                + $"{{ public static {DependentCarrierNames.WitnessType(carrier.Kind)} Value => {DependentCarrierNames.Literal(carrier.Value)}; }}");
        }
    }

    private static IntegralSet Missing(IMistType argument)
    {
        _ = EmissionDiagnostics.Fallback("slot anchor", argument is CapturedValue captured ? captured.WrittenName : TypeDisplay.Mist(argument), "everything");
        return IntegralSet.Everything;
    }

    private static string Of(TypeParameter slot, IntegralSet values, bool deferred)
    {
        var kind = Kind(slot);
        var anchor = Anchor(values);
        var value = Value(kind, anchor);

        if(values.Intervals is [{ Low: { } low, High: { } high }] && low == high)
        {
            var single = DependentCarrierNames.Carrier(value)!;
            Need(single, kind, value);
            return deferred ? TypeNames.Of("", single) : single;
        }

        var name = $"Anchor_{kind}_{string.Join("_or_", values.Intervals.Select(interval => $"{Bound(interval.Low, "Min")}_{Bound(interval.High, "Max")}"))}";
        Need(name, kind, value);
        return deferred ? TypeNames.Of("", name) : name;
    }

    private static void Need(string name, DependentKind kind, object value)
    {
        _ = current?.needed.TryAdd(name, (kind, value));
    }

    private static DependentKind Kind(TypeParameter slot)
    {
        return slot.Domain is { } domain && DependentDomains.Primitive(domain) is { } primitive
            ? DependentDomains.KindOf(primitive) ?? DependentKind.Integral
            : DependentKind.Integral;
    }

    private static BigInteger Anchor(IntegralSet values)
    {
        BigInteger? best = null;

        foreach(var interval in values.Intervals)
        {
            var nearest = interval switch
            {
                { Low: { } low } when low > 0 => low,
                { High: { } high } when high < 0 => high,
                _ => BigInteger.Zero,
            };

            if(best is null || BigInteger.Abs(nearest) < BigInteger.Abs(best.Value))
            {
                best = nearest;
            }
        }

        return best ?? BigInteger.Zero;
    }

    private static object Value(DependentKind kind, BigInteger anchor)
    {
        return kind switch
        {
            DependentKind.Bool => !anchor.IsZero,
            DependentKind.Char => (char)(int)anchor,
            _ => anchor > long.MaxValue ? (ulong)anchor : (long)anchor,
        };
    }

    private static string Bound(BigInteger? bound, string open)
    {
        return bound switch
        {
            null => open,
            { Sign: < 0 } negative => $"Neg{(-negative).ToString(CultureInfo.InvariantCulture)}",
            { } value => value.ToString(CultureInfo.InvariantCulture),
        };
    }
}