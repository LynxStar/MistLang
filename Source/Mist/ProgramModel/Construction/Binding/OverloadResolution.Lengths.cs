using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    /// <summary>
    /// The candidate read a second time, once it did not take the arguments as they are typed: a sized array may
    /// now drop its length, as it does for a lone candidate. A second reading rather than a wider first one,
    /// because `Put(int[3], Object)` beside `Put(int[], string)` would tie for an `int[3]` and a string if both
    /// were admitted at once; <see cref="DropsKeptLength"/> leaves out the one that drops what the other keeps.
    /// </summary>
    private static Applicant<T> ErasingLengths<T>(Applicant<T> candidate, IReadOnlyList<Expression> arguments, TypeInterner interner)
        where T : class, IOverload
    {
        var parameters = ValuePack.Expand(candidate.Method.ParametersList, candidate.Substitution, interner);

        var erasing = candidate with
        {
            Form = CallForm.Of(parameters, arguments, (argument, collection) => ErasesLength(argument.Type, collection, interner)),
            ErasesLengths = true,
        };

        return arguments.Index().Any(argument => drops(argument.Item.Type, ParameterType(erasing, argument.Index, arguments, interner)))
            ? erasing
            : candidate;

        bool drops(IMistType argument, IMistType parameter)
        {
            return !ConversionRelation.IsImplicit(argument, parameter) && ErasesLength(argument, parameter, interner);
        }
    }

    private static bool DropsKeptLength<T>(
        Applicant<T> candidate, List<Applicant<T>> applicable, IReadOnlyList<Expression> arguments, TypeInterner interner)
        where T : class, IOverload
    {
        return Enumerable.Range(0, arguments.Count).Any(i => HasLength(arguments[i].Type, interner)
            && !keeps(candidate, i)
            && applicable.Exists(other => keeps(other, i)));

        bool keeps(Applicant<T> taker, int i)
        {
            return UnsizedArray.Of(ParameterType(taker, i, arguments, interner), interner) is not null;
        }
    }

    private static bool HasLength(IMistType argument, TypeInterner interner)
    {
        return ConversionClassifier.Normalized(ConversionRelation.Unrefined(argument), interner) is ConstructedType { TypeArguments: [_, var length] } array
            && WellKnownTypes.HasErasedLength(array.Definition)
            && length is not (UnknownType or UnknownValueType);
    }

    private static bool ErasesLength(IMistType argument, IMistType parameter, TypeInterner interner)
    {
        return HasLength(argument, interner)
            && ConversionClassifier.IsImplicit(ConversionRelation.Unrefined(argument), ConversionRelation.Unrefined(parameter), interner);
    }

    private static int CompareErasures(IMistType argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var sized = ConversionClassifier.Normalized(ConversionRelation.Unrefined(argument), interner);
        left = ConversionClassifier.Normalized(ConversionRelation.Unrefined(left), interner);
        right = ConversionClassifier.Normalized(ConversionRelation.Unrefined(right), interner);

        var leftOnlyErases = ConversionClassifier.AgreesUpToUnknownValues(sized, left);
        var rightOnlyErases = ConversionClassifier.AgreesUpToUnknownValues(sized, right);

        if(leftOnlyErases != rightOnlyErases)
        {
            return leftOnlyErases ? -1 : 1;
        }

        var leftToRight = ConversionClassifier.AgreesUpToUnknownValues(left, right);
        var rightToLeft = ConversionClassifier.AgreesUpToUnknownValues(right, left);

        return leftToRight == rightToLeft ? 0 : leftToRight ? -1 : 1;
    }
}