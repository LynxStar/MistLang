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

    public static Value? TupleElement(FactState state, Term tuple, IReadOnlyList<int> path)
    {
        if(tuple is not { Constant.IsZero: true, Variables: [var owner] } || !tuple.Multipliers[0].IsOne)
        {
            return null;
        }

        foreach(var position in path)
        {
            if(SlotRoute.Position(owner, owner.Type, position) is not (var route, _) || state.Unseen.Contains(route.Holder.Member)
                || route.Follow(state.Bindings) is not { } element)
            {
                return null;
            }

            owner = element;
        }

        return owner;
    }

    public static Term? Value(FactState state, Value owner, TypeParameter parameter)
    {
        var member = parameter.DeclaringType switch
        {
            AbstractType @abstract => (object)new AbstractSlot(parameter, Reaching(owner.Type, @abstract)?.FullyQualifiedName ?? ""),
            ClassType or StructType => parameter,
            _ => null,
        };

        return member is not null && new SlotRoute(owner, member).Follow(state.Bindings) is { } held ? new Term(held) : null;
    }

    public static FactState Copy(FactState state, FactReading reading, Value from, Value to, Expression value, IMistType type)
    {
        if(value is TupleLiteralExpression tuple)
        {
            for(var i = 0; i < tuple.Elements.Count && SlotRoute.Position(to, type, i) is (var route, var elementType); i++)
            {
                var element = tuple.Elements[i];
                if((HasSlots(elementType) || (element is TupleLiteralExpression && HasTupleSlots(elementType)))
                    && state.Results.GetValueOrDefault(element) is { Constant.IsZero: true, Variables: [var held] } read
                    && read.Multipliers[0].IsOne)
                {
                    var snapshot = reading.Fresh(ref state, elementType, held.DisplayName, held.Node);
                    state = Copy(state, reading, held, snapshot, element, elementType);
                    state = state with { Bindings = route.Bind(state.Bindings, snapshot) };
                }
            }

            return state;
        }

        if(!HasSlots(type))
        {
            return state;
        }

        if(!ReferenceEquals(from, to))
        {
            // Materialize the source's immutable slots against its current value before either storage location changes.
            foreach(var (closing, parameter) in DependentSlots(value.Type))
            {
                var read = Read(value, parameter, closing);
                if(Argument(read, parameter) is { } argument && !StandsForOneValue(argument))
                {
                    _ = reading.Follow(ref state, read, SlotRoute.Read(from, read, parameter));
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