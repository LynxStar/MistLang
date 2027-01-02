using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IValueFacts
{
    bool Flattened(IParameter parameter);
    bool HasDefault(IParameter parameter);
    ITupleType? Tuple(IMistType entity);
    IMistType? SpreadOperand(IMistType entity);
    bool IsPack(ITypeParameter parameter);
}

public interface IExpansion
{
    IMistType Apply(IMistType entity);
    IReadOnlyList<IMistType>? Elements(IMistType entity);
    IMistType Wrap(IMistType spread);
    void Keep(IParameter parameter);
    void Retype(IParameter parameter, string name, IMistType entity, bool flattened);
}

public static class ValueSlots
{
    public static int? FlattenedSlot(IReadOnlyList<IParameter> parameters, IValueFacts facts)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(facts.Flattened(parameters[i]))
            {
                return i;
            }
        }

        return null;
    }

    public static bool AcceptsCount(IReadOnlyList<IParameter> parameters, int count, IValueFacts facts)
    {
        if(FlattenedSlot(parameters, facts) is int slot)
        {
            return count >= parameters.Count - 1
                || (slot == parameters.Count - 1 && Defaults(parameters, count, slot, facts));
        }

        return count <= parameters.Count && Defaults(parameters, count, parameters.Count, facts);
    }

    private static bool Defaults(IReadOnlyList<IParameter> parameters, int start, int end, IValueFacts facts)
    {
        for(var i = Math.Max(0, start); i < end; i++)
        {
            if(!facts.HasDefault(parameters[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static int OmittedDefaults(IReadOnlyList<IParameter> parameters, int count, IValueFacts facts)
    {
        if(FlattenedSlot(parameters, facts) is int slot)
        {
            if(count >= parameters.Count - 1)
            {
                return 0;
            }

            return slot - count;
        }

        return Math.Max(0, parameters.Count - count);
    }

    public static IMistType? ElementOf(IParameter parameter, IValueFacts facts, ICollectionFacts collections)
    {
        if(facts.Flattened(parameter))
        {
            return CollectionRules.ElementOf(parameter.Type, collections);
        }

        return null;
    }

    public static int SlotOf(IReadOnlyList<IParameter> parameters, int count, int index, IValueFacts facts)
    {
        if(FlattenedSlot(parameters, facts) is int slot && index >= slot)
        {
            return Math.Max(slot, parameters.Count - (count - index));
        }

        return index;
    }

    public static IReadOnlyList<IMistType> Absorbed(int slots, IReadOnlyList<IMistType> arguments, int slot)
    {
        var end = arguments.Count - (slots - slot - 1);
        var middle = new List<IMistType>(Math.Max(0, end - slot));
        for(var i = slot; i < end; i++)
        {
            middle.Add(arguments[i]);
        }

        return middle;
    }

    private static IMistType? SoleSpread(IMistType entity, IValueFacts facts)
    {
        if(facts.Tuple(entity) is ITupleType tuple && tuple.ElementTypes.Count == 1
            && facts.SpreadOperand(tuple.ElementTypes[0]) is not null)
        {
            return tuple.ElementTypes[0];
        }

        return null;
    }

    public static IMistType AbsorbedAs(IMistType entity, bool forwarded, IValueFacts facts)
    {
        if(forwarded)
        {
            return SoleSpread(entity, facts) ?? entity;
        }

        return entity;
    }

    public static ITypeParameter? PackParameterOf(IParameter parameter, IValueFacts facts)
    {
        if(facts.Flattened(parameter) && SoleSpread(parameter.Type, facts) is IMistType spread
            && facts.SpreadOperand(spread) is ITypeParameter pack && facts.IsPack(pack))
        {
            return pack;
        }

        return null;
    }

    public static void Expand(IReadOnlyList<IParameter> parameters, IValueFacts facts, IExpansion output)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if(PackParameterOf(parameter, facts) is ITypeParameter pack
                && output.Elements(output.Apply(pack)) is IReadOnlyList<IMistType> elements)
            {
                for(var j = 0; j < elements.Count; j++)
                {
                    var name = parameter.Name;
                    if(elements.Count > 1)
                    {
                        name = $"{name}{j + 1}";
                    }

                    var element = elements[j];
                    var symbolic = facts.SpreadOperand(element) is not null;
                    if(symbolic)
                    {
                        element = output.Wrap(element);
                    }

                    Emit(parameter, name, element, symbolic, output);
                }
            }
            else
            {
                Emit(parameter, parameter.Name, output.Apply(parameter.Type), facts.Flattened(parameter), output);
            }
        }
    }

    private static void Emit(IParameter parameter, string name, IMistType entity, bool flattened, IExpansion output)
    {
        if(ReferenceEquals(entity, parameter.Type) && name == parameter.Name)
        {
            output.Keep(parameter);
        }
        else
        {
            output.Retype(parameter, name, entity, flattened);
        }
    }
}