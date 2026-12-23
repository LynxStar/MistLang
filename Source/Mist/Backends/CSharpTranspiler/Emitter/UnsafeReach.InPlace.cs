using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An absorbed body is a C# struct's own, where no lambda may read <c>this</c> or a parameter passed by reference, and a body
/// reaching a hidden member may await, so a write keeps every operand of the program outside the one lambda it passes, which
/// only names the accessor.
/// </summary>
internal sealed partial class UnsafeReach
{
    public static bool RefusesConditional(InvocationExpression call)
    {
        return call is { Method: { } method, Receiver: MemberAccessExpression { IsConditional: true } access } && OptionalUnion.IsVoid(method.ReturnType)
            && (current ?? Reaching(call)) is { } reach && (reach.absorbs || reach.hides) && reach.IsRefused(method, reach.Held(access.Receiver));
    }

    public static string Entered(IMistType slot, string value)
    {
        return $"({TypeNameEmitter.Emit(slot)})({value})";
    }

    private string Stored(AssignmentExpression assignment, Replay at, Func<string, string> get, string set, string value)
    {
        var entered = Entered(assignment.Target.Type, value);
        if(!assignment.IsCoalescing)
        {
            return Stored(at.Receiver, at.Position ?? "(object?)null", set, entered);
        }

        var (first, key) = Keyed(at);
        var read = get(first is null ? at.Receiver : $"{at.Receiver}, {first}");
        return $"_ = {read} ?? {Stored(at.Again, key, set, entered)}";
    }

    private string Updated(CompoundAssignmentExpression compound, Replay at, Func<string, string> get, string set, Func<string, string> operate)
    {
        var (first, key) = Keyed(at);
        var old = BodyEmitter.TemporaryName();
        var read = get(first is null ? at.Again : $"{at.Again}, {key}");
        var updated = Entered(compound.Target.Type, operate(old));
        if(compound.IncrementForm != IncrementForm.Postfix)
        {
            return Stored(at.Receiver, first ?? key, set, $"({read} is var {old} ? {updated} : default!)");
        }

        var helper = accessors.Helper("Exchanged", name =>
        [
            $"private static __T {name}<__TTarget, __TKey, __T>(in __TTarget target, __TKey key, {Setter()}<__TTarget, __TKey, __T> set, __T old, __T updated) where __TTarget : allows ref struct where __TKey : allows ref struct",
            "{",
            "    set(target, key, updated);",
            "    return old;",
            "}",
        ]);
        return $"{helper}({at.Receiver}, {first ?? key}, (in __t, __k, __v) => {set}, ({read} is var {old} ? {old} : default!), {updated})";
    }

    private string Stored(string target, string key, string set, string value)
    {
        var helper = accessors.Helper("Stored", name =>
        [
            $"private static __T {name}<__TTarget, __TKey, __T>(in __TTarget target, __TKey key, {Setter()}<__TTarget, __TKey, __T> set, __T value) where __TTarget : allows ref struct where __TKey : allows ref struct where __T : allows ref struct",
            "{",
            "    set(target, key, value);",
            "    return value;",
            "}",
        ]);
        return $"{helper}({target}, {key}, (in __t, __k, __v) => {set}, {value})";
    }

    private string Setter()
    {
        return accessors.Helper("Store", name =>
            [$"private delegate void {name}<__TTarget, __TKey, __T>(in __TTarget target, __TKey key, __T value) where __TTarget : allows ref struct where __TKey : allows ref struct where __T : allows ref struct;"]);
    }

    private string Built()
    {
        return accessors.Helper("Built", name =>
        [
            $"private static __T {name}<__T>(bool written, __T target) where __T : allows ref struct",
            "{",
            "    return target;",
            "}",
        ]);
    }

    private static (string? First, string Key) Keyed(Replay at)
    {
        if(at.Position is not { } position)
        {
            return (null, "(object?)null");
        }

        var key = BodyEmitter.TemporaryName();
        return ($"({position} is var {key} ? {key} : default)", key);
    }

    /// <summary>
    /// Whether a type around the moved body still derives from the one declaring the protected member. C# admits an instance
    /// member there only through a receiver of that type.
    /// </summary>
    private bool Inherits(MemberType declaring, bool isStatic, IMistType? receiverType)
    {
        var body = BodyEmitter.EnclosingType is { } enclosing ? Definition(enclosing) as MistType : null;
        for(var place = body ?? home; place is not null; place = ReferenceEquals(place, home) ? relocatedTo : place.DeclaringType)
        {
            if(DerivesFrom(place, declaring) && (isStatic || ReferenceEquals(receiverType, receiver) || DerivesFrom(receiverType, place)))
            {
                return true;
            }
        }

        return false;
    }

    internal sealed record Replay(string Receiver, string Again, string? Position);

    internal sealed record Entries(string Open, string Target, string Lead, Func<string, string> Write, string Close, string? Value = null);
}