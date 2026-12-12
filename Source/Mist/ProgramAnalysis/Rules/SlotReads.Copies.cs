using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class SlotReads
{
    public static bool HasTupleSlots(IMistType type)
    {
        return Plain(type) is ITupleType tuple && tuple.ElementTypes.Any(element => HasSlots(element) || HasTupleSlots(element));
    }

    public static FactState Copy(FactState state, FactReading reading, Value from, Value to, Expression value, IMistType type)
    {
        if(!ReferenceEquals(from, to))
        {
            // Materialize the source's immutable slots against its current value before either storage location changes.
            foreach(var (closing, parameter) in DependentSlots(value.Type))
            {
                var read = Read(value, parameter, closing);
                if(Argument(read, parameter) is { } argument && !StandsForOneValue(argument))
                {
                    _ = reading.HoldSlot(ref state, from, read, parameter);
                }
            }
        }

        return Carry(state, from, to, value, type);
    }

    private static IEnumerable<(ConstructedType Closing, TypeParameter Parameter)> DependentSlots(IMistType type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<IMistType>(Holdings(type));
        while(pending.TryDequeue(out var reached))
        {
            if(!seen.Add(reached.FullyQualifiedName))
            {
                continue;
            }

            if(reached is ConstructedType { Definition: IHasTypeParameters generic } closing)
            {
                foreach(var parameter in generic.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
                {
                    yield return (closing, parameter);
                }
            }

            foreach(var wider in ConversionRelation.Bases(reached))
            {
                pending.Enqueue(wider);
            }
        }
    }
}