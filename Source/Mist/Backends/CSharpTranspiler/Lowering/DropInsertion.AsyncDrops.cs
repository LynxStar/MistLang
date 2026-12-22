using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The task an inserted <c>Drop</c> hands back, which nothing else holds and the release therefore completes
/// (func-async-auto-await-fix 2.3, structured-concurrency 7.1): an await where the site says its C# body may suspend, a
/// blocking completion anywhere else.
/// </summary>
internal static partial class DropInsertion
{
    public static bool AwaitsDrop(IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        if(Optional(type) is { } present)
        {
            return AwaitsDrop(present);
        }

        if(UnionDropEmitter.Carrier(type) is { } union)
        {
            return union.Constituents.Any(member => DropsAtScopeExit(member) && AwaitsDrop(member));
        }

        if(ArrayPayload(type) is { } element)
        {
            return UnionDropEmitter.Carrier(element) is null && AwaitsDrop(element);
        }

        return !ResultDropEmitter.Needed(type) && !RefStructs.Is(type) && TaskOfDrop(type) is not null
            && !(StructDrop(type) is { } drop && AsyncStructReceiver.NeedsCell(drop));
    }

    /// <summary>
    /// The full release of a value, every union member that has a drop included, as a statement.
    /// </summary>
    public static string Release(string value, IMistType type, bool awaits)
    {
        var closed = TypeNameEmitter.Closed(type);
        return awaits && AwaitsDrop(closed) && !(UnionDropEmitter.Carrier(closed) is { } union && UnionDropEmitter.NarrowsAtScopeExit(union))
            ? AwaitedDrop(value, closed)
            : $"{DropChain(value, type)};";
    }

    private static string AwaitedDrop(string value, IMistType type, string? construction = null)
    {
        if(Optional(type) is { } inner)
        {
            var present = BodyEmitter.TemporaryName();
            return $"if ({value} is {{ }} {present}) {{ {AwaitedDrop(present, inner, construction)} }}";
        }

        if(UnionDropEmitter.Carrier(type) is not null)
        {
            return $"await {value}.{UnionDropEmitter.AwaitAtScopeExit}();";
        }

        if(ArrayPayload(type) is { } element)
        {
            var item = BodyEmitter.TemporaryName();
            return $"foreach (var {item} in {value}) {{ {AwaitedDrop(item, TypeNameEmitter.Closed(element))} }}";
        }

        return $"{DropChain(value, type, construction: construction, awaits: true)};";
    }

    private static IMistType? TaskOfDrop(IMistType type)
    {
        if(ExitAction(type) is not "Drop" || SynthesizesDrop(type))
        {
            return null;
        }

        var drop = StructDrop(type) ?? DeclaredDrop(type) ?? (InheritedDrop(type) is { } inherited ? DeclaredDrop(inherited) : null);
        if(drop is null)
        {
            return null;
        }

        var returned = drop.ReturnType;
        return AsyncPromotion.IsPromoted(drop) ? AsyncPromotion.WrapReturn(returned)
            : TaskResult.IsTask(Optional(returned) ?? returned) ? returned
            : null;
    }

    private static Method? DeclaredDrop(IMistType type)
    {
        return Declares(type) ? ((MemberType)Definition(type)).MethodsList.Find(method => method.Name == "Drop" && method.ParametersList.Count == 0) : null;
    }

    private static IMistType CompleteTask(ref string call, IMistType task, IMistType type, bool awaits)
    {
        var returned = task;
        while(TaskResult.Of(Optional(returned) ?? returned) is { } result)
        {
            var optional = Optional(returned) is not null;
            var held = call.StartsWith("await ", StringComparison.Ordinal) ? $"({call})" : call;
            call = awaits && !optional
                ? $"await {call}"
                : $"{held}{(optional ? "?" : "")}{(TaskResult.IsValueTask(Optional(returned) ?? returned) ? ".AsTask()" : "")}.GetAwaiter().GetResult()";
            returned = type is ConstructedType constructed && Definition(type) is MemberType definition ? Substituted(result, definition, constructed) : result;
        }

        return returned;
    }
}