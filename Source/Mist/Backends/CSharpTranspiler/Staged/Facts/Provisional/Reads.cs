using Mist.Backends.CSharpTranspiler.Staged.Data;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal enum ReadAnswer
{
    Fixed,

    Copied,

    Place,
}

/// <summary>
/// Whether an input is final at the moment it is read is answered from the kind of thing read and from nothing else:
/// not the construct that reads it and not the inputs that follow. The answer is fixed only where no step can store to
/// what was read. A kind without an answer stops the lowering, so a new kind cannot be read as fixed by omission.
/// </summary>
internal static class Reads
{
    public static ReadAnswer Of(Operand operand)
    {
        return operand switch
        {
            Constant => ReadAnswer.Fixed,
            LocalValue read => Of(read.Local),
            LocalPlace or MemberPlace or StaticPlace or ElementPlace or PayloadPlace or ChosenPlace => ReadAnswer.Place,
            _ => throw new InvalidOperationException($"Reads has no answer for the operand {operand.GetType().Name}."),
        };
    }

    public static ReadAnswer Of(LoweredLocal local)
    {
        return local.Kind switch
        {
            LoweredLocalKind.Self or LoweredLocalKind.Temporary =>
                local.Passing == ArgumentPassing.Value ? ReadAnswer.Fixed : ReadAnswer.Copied,
            LoweredLocalKind.ValueParameter => ReadAnswer.Fixed,
            LoweredLocalKind.Parameter or LoweredLocalKind.Declared or LoweredLocalKind.Counter or LoweredLocalKind.OwnershipFlag => ReadAnswer.Copied,
            _ => throw new InvalidOperationException($"Reads has no answer for the local kind {local.Kind}."),
        };
    }

    public static Operand Settle(Operand operand, Func<LocalValue, Operand> copy)
    {
        return Of(operand) switch
        {
            ReadAnswer.Fixed => operand,
            ReadAnswer.Copied => copy((LocalValue)operand),
            _ => Settle((Place)operand, copy),
        };
    }

    private static Place Settle(Place place, Func<LocalValue, Operand> copy)
    {
        switch(place)
        {
            case LocalPlace or StaticPlace or ChosenPlace:
                return place;

            case MemberPlace member:
                var holder = Settle(member.Holder, copy);
                return ReferenceEquals(holder, member.Holder) ? member
                    : new MemberPlace(member.Origin, holder, member.Member, member.Type) { Storage = member.Storage };

            case PayloadPlace payload:
                var optional = Settle(payload.Optional, copy);
                return ReferenceEquals(optional, payload.Optional) ? payload : new PayloadPlace(payload.Origin, optional, payload.Type);

            case ElementPlace element:
                var (array, index) = (Settle(element.Holder, copy), Settle(element.Index, copy));
                return ReferenceEquals(array, element.Holder) && ReferenceEquals(index, element.Index) ? element
                    : new ElementPlace(element.Origin, array, index, element.Type);

            default:
                throw new InvalidOperationException($"Reads has no answer for the parts of the place {place.GetType().Name}.");
        }
    }
}