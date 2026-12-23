using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A tuple holding a struct closing <see cref="SlotBases"/> answers, as an element or in a nested tuple, holds the
/// struct boxed as its base, and C# copying the tuple copies only the reference. A read of such a tuple from a place, a
/// local, an element or a tuple's element, therefore rebuilds it with each such struct copied, and a read of such a
/// struct out of a tuple is a copy, as a local holding one is (runtime-dependent-values design, <em>Two routes</em>). A
/// place that is not read as a value, an element's receiver, an assignment's target or an argument lent by location,
/// is not copied. A tuple read other than a local's is bound once, since each element is read from it.
/// </summary>
internal static class BoxedTuples
{
    public static bool CopiesBinding(LocalVariable binding)
    {
        return !binding.IsDiscard && (Boxed(binding.Type) || ViewedStructs.Is(binding.Type) || Holds(binding.Type));
    }

    public static IMistType? Copied(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression or IndexExpression when Holds(expression.Type) => expression.Type,
            MemberAccessExpression access when IsElement(access) && (Holds(access.Type) || Boxed(access.Type)) => access.Type,
            _ => null,
        };
    }

    public static bool IsElement(MemberAccessExpression access)
    {
        return !access.IsConditional && Tuple(access.Receiver.Type) is not null;
    }

    public static bool Holds(IMistType? type)
    {
        return Tuple(type) is { } tuple && TypeNameEmitter.Expand(tuple.ElementTypes).Any(element => Boxed(element) || ViewedStructs.Is(element) || Holds(element));
    }

    public static string Copy(IMistType type, string read, string? bound, bool preserveDefault = false)
    {
        if(ViewedStructs.Is(type))
        {
            return ViewedStructs.Copy(read);
        }

        if(Boxed(type))
        {
            return CopyBox(read, preserveDefault);
        }

        return bound is null ? Rebuilt(type, read, preserveDefault) : $"({read} switch {{ var {bound} => {Rebuilt(type, bound, preserveDefault)} }})";
    }

    private static string CopyBox(string read, bool preserveDefault)
    {
        // An unfilled array slot holds no box, and binding it in a loop must still reach the body.
        return preserveDefault ? $"({read}?.{SlotBases.Copy})!" : $"{read}.{SlotBases.Copy}";
    }

    private static string Rebuilt(IMistType type, string read, bool preserveDefault)
    {
        var parts = TypeNameEmitter.Expand(Tuple(type)!.ElementTypes)
            .Select((element, position) => (element, path: $"{read}.{ValueTupleNesting.Path(position)}"))
            .Select(each => Boxed(each.element) ? CopyBox(each.path, preserveDefault)
                : ViewedStructs.Is(each.element) ? ViewedStructs.Copy(each.path)
                : Holds(each.element) ? Rebuilt(each.element, each.path, preserveDefault) : each.path)
            .ToList();

        return parts.Count == 1 ? $"{TypeNames.Of("System.ValueTuple")}.Create({parts[0]})" : $"({string.Join(", ", parts)})";
    }

    private static bool Boxed(IMistType? type)
    {
        return SlotBases.Answered(type) is { } based && SlotBases.IsCopied(based);
    }

    private static ITupleType? Tuple(IMistType? type)
    {
        var closed = type is null ? null : TypeNameEmitter.Closed(type);

        while(closed is TypeAlias { AliasedType: { } aliased })
        {
            closed = TypeNameEmitter.Closed(aliased);
        }

        return closed as ITupleType;
    }
}