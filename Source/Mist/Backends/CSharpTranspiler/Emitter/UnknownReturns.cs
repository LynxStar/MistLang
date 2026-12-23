using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal enum UnknownReturn
{
    Declared,
    Value,
    Location,
    ReadonlyLocation,
}

/// <summary>
/// The runtime binder cannot answer a location, so a member that returns one is reached through a relay that answers a delegate
/// returning it, which the caller casts to the type it knows and invokes. The relay answers the value where no such delegate can be
/// written: the caller has no name for a type closed with <c>unknown</c>, a closure cannot hold a by-ref parameter, and
/// a conditional receiver may leave nothing to locate.
/// </summary>
internal static class UnknownReturns
{
    private const string Runtime = "MistLocation";

    private const string ReadonlyRuntime = "MistReadonlyLocation";

    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static UnknownReturn Of(MemberModifiers modifiers, IMistType type, bool isConditional, IEnumerable<Parameter>? parameters = null, Method? method = null)
    {
        return !modifiers.IsRef ? UnknownReturn.Declared
            : isConditional || TypeParameterOccurrences.BearsUnknown(type) || parameters?.Any(parameter => !CanBeHeld(parameter, method)) == true ? UnknownReturn.Value
            : modifiers.ReturnsReadonlyRef ? UnknownReturn.ReadonlyLocation : UnknownReturn.Location;
    }

    public static bool IsLocation(UnknownReturn returned)
    {
        return returned is UnknownReturn.Location or UnknownReturn.ReadonlyLocation;
    }

    public static string Answer(UnknownReturn returned, IMistType type, string member)
    {
        return IsLocation(returned) ? $"({Delegate(returned, type)})(() => ref {member})" : member;
    }

    public static string Opening(UnknownReturn returned, IMistType type)
    {
        return IsLocation(returned) ? $"(({Delegate(returned, type)})" : "";
    }

    public static string Closing(UnknownReturn returned)
    {
        return IsLocation(returned) ? ")()" : "";
    }

    private static bool CanBeHeld(Parameter parameter, Method? method)
    {
        return !parameter.Modifier.IsRef && ArgumentKeywords.For(parameter, method).Length == 0
            && !LendingConvention.PassesLocation(parameter) && !RefStructs.Is(TypeNameEmitter.Closed(parameter.Type));
    }

    private static string Delegate(UnknownReturn returned, IMistType type)
    {
        Used = true;
        return $"{TypeNames.Of(returned == UnknownReturn.Location ? Runtime : ReadonlyRuntime)}<{TypeNameEmitter.Emit(type)}>";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"internal delegate ref TValue {Runtime}<TValue>();");
        writer.WriteLine($"internal delegate ref readonly TValue {ReadonlyRuntime}<TValue>();");
    }
}