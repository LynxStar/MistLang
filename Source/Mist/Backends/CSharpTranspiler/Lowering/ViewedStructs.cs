using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A struct closed with <c>unknown</c> that no nominal base answers is held boxed, as <c>dynamic</c>, and C# copies only
/// the reference to the box. The box is therefore copied where the struct is bound by a test and where it enters a place.
/// It is not copied where it is read, unlike a struct <see cref="SlotBases"/> answers: a read is also how a member's
/// receiver is spelled, and a write through a copied receiver would be lost.
/// </summary>
internal static class ViewedStructs
{
    [ThreadStatic]
    private static HashSet<LocalVariable>? unboxed;

    public static void Reset()
    {
        unboxed = null;
    }

    public static void Unbox(LocalVariable binding)
    {
        _ = (unboxed ??= new(ReferenceEqualityComparer.Instance)).Add(binding);
    }

    public static bool IsUnboxed(LocalVariable binding)
    {
        return unboxed?.Contains(binding) == true;
    }

    public static bool Is(IMistType? type)
    {
        return type is not null && UnknownClosings.Of(OptionalUnion.InnerType(ErasedShape.Unwrapped(type)) ?? type) is { Definition: StructType { IsRef: false } };
    }

    public static bool Shares(Expression value)
    {
        return value switch
        {
            LocalReferenceExpression { Local: var local } => !IsUnboxed(local) && Is(value.Type),
            IndexExpression or MemberAccessExpression or InvocationExpression => Is(value.Type),
            _ => false,
        };
    }

    public static string Copy(string read)
    {
        return $"(({TypeNameEmitter.Dynamic}){(ViewConversions.EnterStructs() ? UnknownClosings.Copier() : $"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.GetObjectValue")}((object){read}))";
    }
}