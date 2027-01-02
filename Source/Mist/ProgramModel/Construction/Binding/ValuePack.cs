using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ValuePack
{
    internal static IValueFacts Facts { get; } = new ValueFacts();

    public static int? FlattenedSlot(IReadOnlyList<Parameter> parameters)
    {
        return ValueSlots.FlattenedSlot(parameters, Facts);
    }

    public static bool AcceptsCount(IReadOnlyList<Parameter> parameters, int argumentCount)
    {
        return ValueSlots.AcceptsCount(parameters, argumentCount, Facts);
    }

    public static int OmittedDefaults(IReadOnlyList<Parameter> parameters, int argumentCount)
    {
        return ValueSlots.OmittedDefaults(parameters, argumentCount, Facts);
    }

    public static TypeParameter? PackParameterOf(Parameter parameter)
    {
        return (TypeParameter?)ValueSlots.PackParameterOf(parameter, Facts);
    }

    public static IMistType? ElementOf(Parameter parameter)
    {
        return ValueSlots.ElementOf(parameter, Facts, ParamsCollection.Facts);
    }

    public static int SlotOf(IReadOnlyList<Parameter> parameters, int argumentCount, int index)
    {
        return ValueSlots.SlotOf(parameters, argumentCount, index, Facts);
    }

    public static IReadOnlyList<IMistType> Absorbed(
        IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType> argumentTypes, int flattened)
    {
        return ValueSlots.Absorbed(parameters.Count, argumentTypes, flattened);
    }

    public static IMistType AbsorbedAs(Expression argument)
    {
        return ValueSlots.AbsorbedAs(argument.Type, argument is SpreadExpression, Facts);
    }

    public static IReadOnlyList<Parameter> Expand(
        IReadOnlyList<Parameter> parameters, TypeSubstitution substitution, TypeInterner? interner)
    {
        var output = new Expansion(parameters.Count, substitution, interner);
        ValueSlots.Expand(parameters, Facts, output);
        return output.Parameters;
    }

    private sealed class ValueFacts : IValueFacts
    {
        public bool Flattened(IParameter parameter)
        {
            return ((Parameter)parameter).IsFlattened;
        }

        public bool HasDefault(IParameter parameter)
        {
            return ((Parameter)parameter).HasNativeDefault;
        }

        public ITupleType? Tuple(IMistType entity)
        {
            return entity as TupleType;
        }

        public IMistType? SpreadOperand(IMistType entity)
        {
            return (entity as SpreadType)?.Operand;
        }

        public bool IsPack(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).IsPack;
        }
    }

    private sealed class Expansion(int capacity, TypeSubstitution substitution, TypeInterner? interner) : IExpansion
    {
        public List<Parameter> Parameters { get; } = new(capacity);

        public IMistType Apply(IMistType entity)
        {
            return substitution.Apply(entity, interner);
        }

        public IReadOnlyList<IMistType>? Elements(IMistType entity)
        {
            return entity is LiftedType { Value: TypePackValue bound } ? bound.Elements : null;
        }

        public IMistType Wrap(IMistType spread)
        {
            return interner?.GetOrCreateTupleType([spread]) ?? new TupleType([spread]);
        }

        public void Keep(IParameter parameter)
        {
            Parameters.Add((Parameter)parameter);
        }

        public void Retype(IParameter parameter, string name, IMistType entity, bool flattened)
        {
            var source = (Parameter)parameter;
            Parameters.Add(new Parameter(name, entity, source.Modifier)
            {
                IsFlattened = flattened,
                RetainedOwnership = source.RetainedOwnership,
                IsFailed = source.IsFailed,
                HasNativeDefault = source.HasNativeDefault,
                ClrLeavesNull = source.ClrLeavesNull,
            });
        }
    }
}