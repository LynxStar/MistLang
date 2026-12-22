using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The task an inserted <c>Drop</c> hands back, which nothing else holds and the release therefore completes
/// (func-async-auto-await-fix 2.3, structured-concurrency 7.1): an await where the site says its C# body may suspend, a
/// blocking completion in a synchronous one. A release an async body cannot suspend at is owed to the body, which awaits it
/// as it ends.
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

        if(IsDroppableParameter(type) || IsOwnedParameter(type))
        {
            return true;
        }

        return !ResultDropEmitter.Needed(type) && !RefStructs.Is(type) && (TaskOfDrop(type) is not null || CompletesWithin(type, []))
            && !(StructDrop(type) is { } drop && AsyncStructReceiver.NeedsCell(drop));
    }

    /// <summary>
    /// Whether a void <c>Drop</c> completes, before it returns, the task the drop of something it holds hands back.
    /// </summary>
    private static bool CompletesWithin(IMistType type, HashSet<IMistType> seen)
    {
        type = TypeNameEmitter.Closed(type);
        if(!seen.Add(type) || type is TypeParameter)
        {
            return false;
        }

        if(UnionMembers.Of(type) is { } members)
        {
            return members.Any(completes);
        }

        if(ArrayPayload(type) is { } element)
        {
            return completes(element);
        }

        if(ExitAction(type) is not "Drop" || Definition(type) is not ConcreteType concrete)
        {
            return false;
        }

        return (type is ConstructedType constructed && constructed.TypeArguments.Any(completes))
            || DroppableStorage(concrete).Any(slot => completes(slot.Type))
            || (concrete.BaseType is { } parent && completes(parent));

        bool completes(IMistType held)
        {
            return (ExitAction(held) is not null && TaskOfDrop(TypeNameEmitter.Closed(held)) is not null) || CompletesWithin(held, seen);
        }
    }

    private static string? OwedDrop(string value, IMistType type, string? construction)
    {
        if(!CanAwait(type, construction) || (construction is not null && PassesConstructionToDrop(type)) || BodyEmitter.Owed() is not { } owed)
        {
            return null;
        }

        LifetimeLowering.RequireRuntime();
        var ended = BodyEmitter.TemporaryName();
        return $"{TypeNames.Of("MistOwnership")}.Owe({owed}, {value}, static async {ended} => {{ {AwaitedDrop(ended, type)} }});";
    }

    private static bool CanAwait(IMistType type, string? construction)
    {
        return AwaitsDrop(type)
            && (construction is null || (UnionDropEmitter.Carrier(type) is null && !IsDroppableParameter(type) && !IsOwnedParameter(type)));
    }

    /// <summary>
    /// The full release of a value, every union member that has a drop included, as a statement.
    /// </summary>
    public static string Release(string value, IMistType type, bool awaits)
    {
        var closed = TypeNameEmitter.Closed(type);
        return awaits && AwaitsDrop(closed) && !(UnionDropEmitter.Carrier(closed) is { } union && UnionDropEmitter.NarrowsAtScopeExit(union))
            ? AwaitedDrop(value, closed)
            : (UnionDropEmitter.Carrier(closed) is null ? OwedDrop(value, closed, null) : null) ?? $"{DropChain(value, type)};";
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

        if(IsDroppableParameter(type) || IsOwnedParameter(type))
        {
            LifetimeLowering.RequireRuntime();
            return $"await {TypeNames.Of("MistOwnership")}.ReleasedAsync({value});";
        }

        if(TaskOfDrop(type) is null)
        {
            LifetimeLowering.RequireRuntime();
            var ended = BodyEmitter.TemporaryName();
            var release = DropChain(ended, type, construction: construction);
            return $"await {TypeNames.Of("MistOwnership")}.EndedAsync({value}, {ended} => {TypeNames.Of("System.Threading.Tasks.Task")}.Run(() => {{ {release}; }}));";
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