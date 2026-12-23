using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The type a .NET extension's receiver is converted to, or null where the call needs no conversion. C# takes a receiver
/// only by an identity, reference or boxing conversion, so every other one Mist admits makes a new value of this type.
/// </summary>
internal static class ConvertedReceivers
{
    public static IMistType? Of(Method? method, IMistType receiver)
    {
        return Taken(method) is { } taken && Converts(receiver, taken) ? taken : null;
    }

    public static IMistType? Taken(Method? method)
    {
        return method is { ClrReceiver: not null, ReceiverBlock.ResolvedReceiverType: { } declared }
            ? method.BlockClosing.Apply(declared, interner: null)
            : null;
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        from = ConversionRelation.Unrefined(from);
        to = ConversionRelation.Unrefined(to);

        if(OptionalUnion.InnerType(to) is { } present)
        {
            return OptionalUnion.InnerType(from) is { } given ? Converts(given, present) : OwnedTypes.IsValue(present) || Converts(from, present);
        }

        return from is ITupleType source && to is ITupleType target
            ? source.ElementTypes.Count == target.ElementTypes.Count
                && source.ElementTypes.Zip(target.ElementTypes).Any(pair => Converts(pair.First, pair.Second))
            : ConversionRelation.WidensNumerically(from.FullyQualifiedName, to.FullyQualifiedName);
    }
}