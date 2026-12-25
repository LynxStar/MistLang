using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A value whose written type names a type parameter, in a body emitted with that parameter's argument in its place. Mist
/// bound the value as the parameter, which converts only to what every argument is (method-overloading 3.2), while C# sees
/// the argument and every implicit conversion it has: an enum to its number, a class to what its operators answer, a
/// <c>char[]</c> to the text an overload writes. So where C# still chooses, the value is written at the type Mist chose.
/// </summary>
internal static class ClosedOperands
{
    public static bool Is(IMistType written)
    {
        return TypeParameterReach.Collect(written).Any(parameter => Closed(parameter) is not TypeParameter) && Closed(written) is not UnknownType;
    }

    public static string? CastAt(IMistType written, IMistType slot)
    {
        if(EnumClosings.IsStoredInPlace(BodyEmitter.Unaliased(written)) && EnumObjects.IsRoot(OptionalUnion.InnerType(slot) ?? slot))
        {
            return TypeNameEmitter.EmitUnannotated(slot);
        }

        return Is(written) && TypeParameterReach.Collect(slot).Count == 0 && !UnknownUnions.Widens(written, slot)
            && (IsRoot(slot) || ConversionRelation.Inherits(Present(written), BodyEmitter.Unaliased(slot))
                || (Closed(written) is ITupleType held && BodyEmitter.Unaliased(slot) is ITupleType asked && !ConversionRelation.IsIdentity(held, asked)))
                ? TypeNameEmitter.EmitUnannotated(slot)
                : null;
    }

    public static IMistType Element(IMistType written, IMistType slot)
    {
        return Is(written) && Indexability.ArrayElement(written) is TypeParameter element && !TypeNameEmitter.IsHeldByReference(element)
            && ParamsCollection.ElementOf(slot) is { } each && IsRoot(each) ? each : slot;
    }

    private static bool IsRoot(IMistType slot)
    {
        return UnknownUnions.HoldsUnknown(slot) || (OptionalUnion.InnerType(slot) ?? slot).FullyQualifiedName == "System.Object";
    }

    private static IMistType Present(IMistType written)
    {
        var closed = Closed(written);
        return OptionalUnion.InnerType(closed) is { } present ? BodyEmitter.Unaliased(present) : closed;
    }

    private static IMistType Closed(IMistType written)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(written));
    }
}