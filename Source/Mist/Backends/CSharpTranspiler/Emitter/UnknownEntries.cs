using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# that turns a value spelled through a receiver closed with <c>unknown</c> into the type the class itself spells.
/// Where the closing sits inside a tuple or an array the two are unrelated C# types, so each part is entered on its own.
/// A value that already has the class's type is passed as it is, which keeps an array's identity.
/// </summary>
internal static class UnknownEntries
{
    private const string Runtime = "MistUnknown";

    private const string ElementRuntime = "MistElement";

    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static bool IsObject(IMistType type)
    {
        return TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) is "object" or "object?" or TypeNameEmitter.Dynamic;
    }

    public static bool HasParts(IMistType viewed, IMistType written)
    {
        return TypeParameterOccurrences.BearsUnknown(viewed) && !IsObject(viewed) && Parts("value", viewed, written, depth: 0) is not null;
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
        return HeldUnions.IsFilled(written) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Enter<{type}>({value})" : $"({type}){value}";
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

        return null;
    }

    private static string? Part(string value, IMistType viewed, IMistType written, int depth)
    {
        return IsObject(viewed) ? Cast(value, written)
            : TypeNameEmitter.Emit(viewed) == TypeNameEmitter.Emit(written) ? value
            : Parts(value, viewed, written, depth);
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
    }

    public static string Element(string type, string? read, string? write)
    {
        Used = true;
        return $"new {TypeNames.Of(ElementRuntime)}<{type}>({read ?? "null!"}, {write ?? "null!"})";
    }
}