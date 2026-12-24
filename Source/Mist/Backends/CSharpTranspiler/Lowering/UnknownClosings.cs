using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The test against a class or struct closed with <c>unknown</c>, which <see cref="TypeNameEmitter"/> spells
/// <c>dynamic</c>: C# has no pattern for "any closing of this declaration", so the object's own class is asked at run
/// time (runtime-dependent-values Requirement 9.7). The asked closing is passed as its nominal C# type, where a type
/// argument spelled <c>object</c> can only be <c>unknown</c> and so admits every argument. An <c>unknown</c> dependent slot
/// is spelled as a stand-in nested in the runtime class, since <c>object</c> breaks the constraint to the slot's carriers,
/// and so is every anchored slot, whose C# argument is a refinement's anchor and whose value is compared beside this test.
/// A declaration emitted once per instantiation has no C# generic its closings share, so each instance that fits is named
/// instead; an instance holds a value-routed slot open, and the slot is compared beside this test.
/// </summary>
internal static class UnknownClosings
{
    private const string Runtime = "MistǀUnknownClosing";

    [ThreadStatic]
    private static SortedSet<DependentKind>? standIns;

    [ThreadStatic]
    private static bool marks;

    [ThreadStatic]
    private static bool exact;

    [ThreadStatic]
    private static bool implementing;

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    [ThreadStatic]
    private static bool records;

    public static void Reset()
    {
        Used = false;
        records = false;
        standIns = null;
        marks = false;
        exact = false;
        implementing = false;
    }

    public static string? StandIn(TypeParameter slot, IMistType argument)
    {
        if(argument is not (UnknownType or UnknownValueType) || !slot.IsDependent
            || slot.Domain is not { } domain || DependentDomains.Primitive(domain) is not { } primitive
            || DependentDomains.KindOf(primitive) is not { } kind || DependentCarrierNames.Witness(kind) is null)
        {
            return null;
        }

        _ = (standIns ??= []).Add(kind);
        return $"{TypeNames.Of(Runtime)}.Any{kind}";
    }

    public static bool ReadsMembers(PropertyPattern property)
    {
        return property.Subpatterns.Count > 0 && Of(property.TypeTest?.NarrowedType ?? property.NarrowedType) is not null;
    }

    public static ConstructedType? Of(IMistType? type)
    {
        if(type is null || Unwrapped(type) is not ConstructedType closing || !(TypeParameterOccurrences.BearsUnknown(closing) || LeavesSlotUnbased(closing)))
        {
            return null;
        }

        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return TypeNameEmitter.Emit(closing) == TypeNameEmitter.Dynamic && TypeNameEmitter.EmitNominal(closing) != TypeNameEmitter.Dynamic
            ? closing
            : null;
    }

    private static bool LeavesSlotUnbased(ConstructedType closing)
    {
        return closing.Definition is MemberType definition && !SlotBases.Eligible(definition)
            && closing.TypeArguments.Zip(definition.TypeParametersList).Any(pair => pair.Second.IsDependent && pair.First is UnknownType or UnknownValueType);
    }

    public static string Test(ConstructedType closing, string value)
    {
        return Test(Asked(closing), value);
    }

    /// <summary>
    /// The same question of a tuple, whose C# type names the refinement of every struct it holds. Only the closings that
    /// leave a slot to be asked admit more than the element's own C# type.
    /// </summary>
    public static string Test(ITupleType tuple, string value)
    {
        return Test(Asked(tuple), value);
    }

    private static string Test(IEnumerable<string> asked, string value)
    {
        Used = true;
        return $"{TypeNames.Of(Runtime)}.Is({value}{string.Concat(asked.Distinct(StringComparer.Ordinal).Select(spelled => $", typeof({spelled})"))})";
    }

    private static IEnumerable<string> Asked(ConstructedType closing)
    {
        var asked = closing.Definition is MemberType definition && UnionSpecialization.Specializes(definition)
            ? UnionSpecialization.InstancesOf(definition).Where(instance => Admits(closing, instance))
            : [closing];
        return asked.Select(Unanchored).Select(TypeNameEmitter.EmitAsked);
    }

    private static IEnumerable<string> Asked(ITupleType tuple)
    {
        IEnumerable<IReadOnlyList<string>> asked = [[]];

        foreach(var element in TypeNameEmitter.Expand(tuple.ElementTypes))
        {
            var spelled = AskedElement(element).ToList();
            asked = [.. asked.SelectMany(before => spelled.Select(next => (IReadOnlyList<string>)[.. before, next]))];
        }

        return asked.Select(ValueTupleNesting.Spelled);
    }

    private static IEnumerable<string> AskedElement(IMistType element)
    {
        switch(Unwrapped(element))
        {
            case ITupleType nested:
                return Asked(nested);

            case ConstructedType closing when SlotBases.Answered(closing) is { Definition: StructType } based:
                implementing = true;
                return [$"{TypeNames.Of(Runtime)}.Implementing<{SlotBases.Spelled(based)}>"];

            case ConstructedType closing when TypeNameEmitter.HasView(closing) || Of(closing) is not null:
                return Asked(closing);

            default:
                exact = true;
                return [$"{TypeNames.Of(Runtime)}.Exactly<{TypeNameEmitter.EmitErased(element)}>"];
        }
    }

    public static string Mark(IMistType converted, string value)
    {
        if(Of(TypeNameEmitter.Closed(converted)) is not { } closing || (closing.Definition is MemberType definition && UnionSpecialization.Specializes(definition)))
        {
            return value;
        }

        Used = marks = true;
        return $"{TypeNames.Of(Runtime)}.Mark({value}, typeof({TypeNameEmitter.EmitAsked(Unanchored(closing))}))";
    }

    public static string Copier()
    {
        Used = marks = true;
        return $"{TypeNames.Of(Runtime)}.Copy";
    }

    public static (string Open, string Close)? Recorded(ConstructedType closing)
    {
        var made = Unanchored(closing);
        var asked = TypeNameEmitter.EmitAsked(made);

        if(TypeNameEmitter.EmitNamed(made).Replace(TypeNameEmitter.Dynamic, "object", StringComparison.Ordinal) == TypeNameEmitter.EmitNominal(made))
        {
            return null;
        }

        Used = true;
        records = true;
        return ($"{TypeNames.Of(Runtime)}.Made(", $", typeof({asked}))");
    }

    private static ConstructedType Unanchored(ConstructedType asked)
    {
        var arguments = asked.TypeArguments.Select((argument, ordinal) =>
            SlotRoutes.ValueRoutedSlot(asked.Definition, ordinal) is { } slot && SlotRoutes.IsAnchored(slot) ? UnknownType.Instance : argument);
        return new ConstructedType(asked.Definition, [.. arguments], asked.Enclosing);
    }

    private static bool Admits(IMistType asked, IMistType held)
    {
        var (target, source) = (Unwrapped(asked), Unwrapped(held));

        return target is UnknownType
            || (target is ConstructedType wide && source is ConstructedType narrow
                ? ReferenceEquals(wide.Definition, narrow.Definition) && wide.TypeArguments.Count == narrow.TypeArguments.Count
                    && wide.TypeArguments.Zip(narrow.TypeArguments).Where((_, ordinal) => SlotRoutes.ValueRoutedSlot(wide.Definition, ordinal) is null)
                        .All(pair => Admits(pair.First, pair.Second))
                : UnionTypeKey.Of(target) == UnionTypeKey.Of(source));
    }

    private static IMistType Unwrapped(IMistType type)
    {
        return ErasedShape.Unwrapped(type) is IQualifiedType qualified ? Unwrapped(qualified.ReferentType) : ErasedShape.Unwrapped(type);
    }

    public static void Emit(CSharpWriter writer)
    {
        var type = TypeNames.Of("System.Type");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Runtime}");
        using var body = writer.Block();
        var held = "value?.GetType()";

        if(records)
        {
            held = $"value is not null && made.TryGetValue(value, out var recorded) ? recorded : {held}";
            writer.WriteLine($"private static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<object, {type}> made = new();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static T Made<T>(T value, {type} closing) where T : class {{ made.AddOrUpdate(value, closing); return value; }}");
            writer.WriteBlankLine();
        }

        writer.WriteLine($"public static bool Is(object? value, params {type}[] closings)");
        using(writer.Block())
        {
            writer.WriteLine($"for (var held = {held}; held is not null; held = held.BaseType)");
            using(writer.Block())
            {
                writer.WriteLine("foreach (var closing in closings) { if (Fits(held, closing)) return true; }");
            }

            if(marks)
            {
                writer.WriteLine("if (value is null || !converted.TryGetValue(value, out var marked)) return false;");
                writer.WriteLine("for (var held = marked; held is not null; held = held.BaseType)");
                using(writer.Block())
                {
                    writer.WriteLine("foreach (var closing in closings) { if (Fits(held, closing)) return true; }");
                }
            }

            writer.WriteLine("return false;");
        }

        if(marks)
        {
            writer.WriteBlankLine();
            writer.WriteLine($"private static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<object, {type}> converted = new();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static object? Mark(object? value, {type} closing)");
            using(writer.Block())
            {
                writer.WriteLine("if (value is not null && !Is(value, closing)) converted.AddOrUpdate(value, closing);");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static object? Copy(object? value)");
            using(writer.Block())
            {
                writer.WriteLine($"var copy = {TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.GetObjectValue(value);");
                writer.WriteLine("return value is not null && converted.TryGetValue(value, out var marked) ? Mark(copy, marked) : copy;");
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine($"private static bool Fits({type} held, {type} closing)");
        using(writer.Block())
        {
            writer.WriteLine("if (held == closing) return true;");
            writer.WriteLine("if (held.IsArray && closing.IsArray) return held.GetArrayRank() == closing.GetArrayRank() && Admits(held.GetElementType()!, closing.GetElementType()!);");
            writer.WriteLine("if (!held.IsGenericType || !closing.IsGenericType || held.GetGenericTypeDefinition() != closing.GetGenericTypeDefinition()) return false;");
            writer.WriteLine("var (arguments, asked) = (held.GetGenericArguments(), closing.GetGenericArguments());");
            writer.WriteLine("for (var i = 0; i < asked.Length; i++) { if (!Admits(arguments[i], asked[i])) return false; }");
            writer.WriteLine("return true;");
        }

        writer.WriteBlankLine();
        var itself = exact ? "asked.IsGenericType && asked.GetGenericTypeDefinition() == typeof(Exactly<>) ? held == asked.GetGenericArguments()[0] : " : "";
        itself += implementing ? "asked.IsGenericType && asked.GetGenericTypeDefinition() == typeof(Implementing<>) ? asked.GetGenericArguments()[0].IsAssignableFrom(held) : " : "";
        writer.WriteLine($"private static bool Admits({type} held, {type} asked) => {itself}asked == typeof(object) || asked.DeclaringType == typeof({Runtime}) || Fits(held, asked) || Names(held, asked);");
        writer.WriteBlankLine();
        writer.WriteLine($"private static bool Names({type} held, {type} asked) => held.IsInterface && asked.IsGenericType && held.IsAssignableFrom(asked) && {TypeNames.Of("System.Array")}.TrueForAll(asked.GetGenericArguments(), each => each == typeof(object));");

        if(exact)
        {
            writer.WriteBlankLine();
            writer.WriteLine("public readonly struct Exactly<T>;");
        }

        if(implementing)
        {
            writer.WriteBlankLine();
            writer.WriteLine("public readonly struct Implementing<T>;");
        }

        foreach(var kind in standIns ?? [])
        {
            writer.WriteBlankLine();
            writer.WriteLine($"public readonly struct Any{kind} : {TypeNames.Of(DependentCarrierNames.Witness(kind)!)} {{ public static {DependentCarrierNames.WitnessType(kind)} Value => default; }}");
        }
    }
}