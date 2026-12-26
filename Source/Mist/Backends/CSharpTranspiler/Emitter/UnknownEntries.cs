using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# that turns a value spelled through a receiver closed with <c>unknown</c> into the type the class itself spells.
/// Where the closing sits inside a tuple, an array or a delegate the two are unrelated C# types, so each part is entered on its own.
/// A value that already has the class's type is passed as it is, which keeps an array's identity.
/// </summary>
internal static class UnknownEntries
{
    private const string Runtime = "MistUnknown";

    private const string ElementRuntime = "MistElement";

    public static string Fits => $"{TypeNames.Of(Runtime)}.Fits";

    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static bool IsObject(IMistType type)
    {
        return TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) is "object" or "object?" or TypeNameEmitter.Dynamic;
    }

    public static bool IsClosed(IMistType written, IMistType closed)
    {
        return TypeParameterOccurrences.BearsUnknown(closed) && !TypeParameterOccurrences.BearsUnknown(written);
    }

    public static bool HasParts(IMistType viewed, IMistType written)
    {
        return TypeParameterOccurrences.BearsUnknown(viewed) && !IsObject(viewed) && Parts("value", viewed, written, depth: 0) is not null;
    }

    public static bool IsArrayOfValues(IMistType type)
    {
        return Indexability.ArrayElement(Present(type)) is { } element && !TypeNameEmitter.IsReferenceKind(element);
    }

    public static string Enter(string value, IMistType viewed, IMistType written)
    {
        if(IsObject(viewed) || Parts(value, viewed, written, depth: 0) is not { } entered)
        {
            return Cast(value, written);
        }

        Used = true;
        return entered;
    }

    public static string EnterWhole(string value, IMistType viewed, IMistType written)
    {
        var entered = Enter(value, viewed, written);
        return Indexability.ArrayElement(Present(written)) is { } element
            ? $"{value} is not {TypeNameEmitter.EmitUnannotated(written)} and {TypeNameEmitter.EmitUnannotated(element)} __whole ? [__whole] : {entered}" : entered;
    }

    public static string Collect(string value, IMistType viewed, IMistType written)
    {
        var entered = Part("__part0", viewed, ParamsCollection.ElementOf(written)!, depth: 1);
        var array = $"{TypeNames.Of("System.Array")}.ConvertAll(({TypeNameEmitter.Emit(viewed)}[]){value}, __part0 => {entered})";
        return IsArray(written) ? array : $"[.. ({array})]";
    }

    public static bool IsArray(IMistType type)
    {
        return Indexability.ArrayElement(Present(type)) is not null;
    }

    public static string Cast(string value, IMistType written)
    {
        var type = TypeNameEmitter.Emit(written);
        return HeldUnions.IsFilled(written) || HeldUnions.IsCopiedWithCarrier(written) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Enter<{type}>({value})" : $"({type}){value}";
    }

    public static bool IsTuple(IMistType type)
    {
        return TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.TupleSlots(Present(type)) is { Count: > 0 };
    }

    /// <summary>
    /// A tuple the runtime binder answers, as the type the caller spells: C# converts no <c>dynamic</c> tuple to one whose parts differ.
    /// </summary>
    public static string Read(string value, IMistType viewed, int depth = 0)
    {
        if(depth == 0 && TypeParameterOccurrences.BearsUnknown(viewed) && IsArray(viewed))
        {
            Used = true;
            var elements = $"[.. ({TypeNames.Of("System.Linq.Enumerable")}.Cast<{TypeNameEmitter.Emit(Indexability.ArrayElement(Present(viewed))!)}>(__part0))]";
            return $"{TypeNames.Of(Runtime)}.Enter<{TypeNames.Of("System.Array")}, {TypeNameEmitter.EmitUnannotated(viewed)}>((object){value}, __part0 => {elements})";
        }

        if(!IsTuple(viewed))
        {
            return UnknownUnions.ReadingView(viewed) is var (opening, closing) ? $"{opening}{value}{closing}" : $"({TypeNameEmitter.Emit(viewed)}){value}";
        }

        Used = true;
        var held = $"__part{depth}";
        var parts = TypeNameEmitter.TupleSlots(Present(viewed))!.Select((slot, i) => Read($"{held}.{ValueTupleNesting.Path(i)}", slot, depth + 1)).ToList();
        var built = parts.Count == 1 ? $"{TypeNames.Of("System.ValueTuple")}.Create({parts[0]})" : $"({string.Join(", ", parts)})";
        return $"{TypeNames.Of(Runtime)}.Enter<{TypeNameEmitter.Dynamic}, {TypeNameEmitter.Emit(viewed)}>((object){value}, {held} => {built})";
    }

    /// <summary>
    /// The receiver a .NET extension takes, read from a view as the type the call closes it with: a sequence of values is no
    /// sequence of objects in C#, so its elements are boxed as they are read. Null where only the object itself names the closing.
    /// </summary>
    public static string? EnterExtended(string receiver, IMistType taken)
    {
        var closed = TypeNameEmitter.Closed(taken);
        if(!TypeParameterOccurrences.BearsUnknown(closed))
        {
            return $"({TypeNameEmitter.Emit(taken)}){receiver}";
        }

        if(Present(taken) is not ConstructedType { TypeArguments: [var element] } sequence
            || sequence.Definition.FullyQualifiedName != WellKnownTypes.IEnumerable.FullyQualifiedName
            || !(IsObject(element) || IsTuple(element) || (IsClosed(taken, closed) && Converts(element, toSpelled: true))))
        {
            return null;
        }

        var (sequences, held) = (TypeNames.Of("System.Linq.Enumerable"), IsTuple(element) ? TypeNameEmitter.Dynamic : TypeNameEmitter.Emit(element));
        var boxed = $"{sequences}.Cast<{held}>(({TypeNames.Of("System.Collections.IEnumerable")}){receiver})";
        return IsTuple(element) ? $"{sequences}.Select({boxed}, __part0 => {Read("__part0", element, depth: 1)})" : boxed;
    }

    /// <summary>
    /// Whether C# converts by reference between the nominal closing and the type a copy spells, so one cast reads a value made in the copy and one made outside it.
    /// A function converts where each of its parameters converts the other way.
    /// </summary>
    private static bool Converts(IMistType type, bool toSpelled)
    {
        var present = Present(type);
        return !DynamicOperands.Respells(present) || present switch
        {
            IFunctionType called => Converts(called.ReturnType, toSpelled) && called.ParameterTypes.All(parameter => Converts(parameter, !toSpelled)),
            _ when Indexability.ArrayElement(present) is { } element => Converts(element, toSpelled),
            _ => toSpelled && DynamicOperands.Spells(present) && !TypeNameEmitter.IsValueKind(present),
        };
    }

    private static string? Parts(string value, IMistType viewed, IMistType written, int depth)
    {
        var (from, to) = (Present(viewed), Present(written));
        var held = $"__part{depth}";
        return Converted(held, from, to, depth + 1) is { } converted
            ? $"{TypeNames.Of(Runtime)}.Enter<{TypeNameEmitter.EmitUnannotated(from)}, {TypeNameEmitter.Emit(written)}>({value}, {held} => {converted})"
            : null;
    }

    private static string? Converted(string held, IMistType from, IMistType to, int depth)
    {
        if(TypeNameEmitter.TupleSlots(from) is { Count: > 0 } viewed && TypeNameEmitter.TupleSlots(to) is { } written && viewed.Count == written.Count)
        {
            var slots = viewed.Zip(written, (view, slot) => (view, slot)).Select((pair, i) => Part($"{held}.Item{i + 1}", pair.view, pair.slot, depth)).ToList();
            return slots.Contains(null) ? null
                : slots.Count == 1 ? $"{TypeNames.Of("System.ValueTuple")}.Create({slots[0]})" : $"({string.Join(", ", slots)})";
        }

        if(Indexability.ArrayElement(from) is { } element && Indexability.ArrayElement(to) is { } stored)
        {
            var each = $"__part{depth}";
            return Part(each, element, stored, depth + 1) is { } entered ? $"{TypeNames.Of("System.Array")}.ConvertAll({held}, {each} => {entered})" : null;
        }

        return DelegateShape.Of(from) is { } called && DelegateShape.Of(to) is { } answered && called.ParameterTypes.Count == answered.ParameterTypes.Count
            && !DelegateShape.UsesReferences(from) && !DelegateShape.UsesReferences(to) ? Invoked(held, called, answered, depth) : null;
    }

    private static string? Invoked(string held, IFunctionType from, IFunctionType to, int depth)
    {
        var parameters = from.ParameterTypes.Select((_, i) => $"__part{depth + i}").ToList();
        var arguments = parameters.Select((name, i) => Part(name, to.ParameterTypes[i], from.ParameterTypes[i], depth + parameters.Count)).ToList();
        if(arguments.Contains(null))
        {
            return null;
        }

        var call = $"{held}({string.Join(", ", arguments)})";
        var awaits = TypeNameEmitter.Emit(from.ReturnType) != TypeNameEmitter.Emit(to.ReturnType) && TaskResult.IsTask(from.ReturnType) && TaskResult.IsTask(to.ReturnType);
        var result = awaits ? Part($"(await {call})", TaskResult.Of(from.ReturnType)!, TaskResult.Of(to.ReturnType)!, depth + parameters.Count)
            : Part(call, from.ReturnType, to.ReturnType, depth + parameters.Count);
        return result is null ? null : $"{(awaits ? "async " : "")}({string.Join(", ", parameters)}) => {result}";
    }

    private static string? Part(string value, IMistType from, IMistType to, int depth)
    {
        return TypeNameEmitter.Emit(from) == TypeNameEmitter.Emit(to) ? value
            : IsObject(from) ? Cast(value, to)
            : IsObject(to) ? HeldUnions.IsFilled(from) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Held({value})" : value
            : Parts(value, from, to, depth);
    }

    private static IMistType Present(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return OptionalUnion.InnerType(closed) is { } inner ? BodyEmitter.Unaliased(inner) : closed;
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("#nullable enable");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        var (read, write) = (TypeNames.Of("System.Func"), TypeNames.Of("System.Action"));
        writer.WriteLine($"internal sealed class {ElementRuntime}<TValue>({read}<TValue> read, {write}<TValue> write)");
        using(writer.Block())
        {
            writer.WriteLine("public TValue Value { get => read(); set => write(value); }");
        }

        writer.WriteLine("");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Runtime}");
        using var body = writer.Block();
        writer.WriteLine($"public static TWritten Enter<TViewed, TWritten>(object? value, {TypeNames.Of("System.Func")}<TViewed, TWritten> enter)");
        using(writer.Block())
        {
            writer.WriteLine("return value is TWritten written ? written : value is null ? default! : enter((TViewed)value);");
        }

        writer.WriteLine("public static bool Fits<TWritten>(object? value) => value is TWritten || (value is null && default(TWritten) is null);");
    }

    public static string Element(string type, string? read, string? write)
    {
        Used = true;
        return $"new {TypeNames.Of(ElementRuntime)}<{type}>({read ?? "null!"}, {write ?? "null!"})";
    }
}