using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    public static OverloadChoice<Constructor> RankConstructors(
        List<Constructor> matching, IReadOnlyList<Expression> arguments, ConstructedType? receiver, TypeInterner interner,
        Func<Expression, IMistType, bool>? accepts = null)
    {
        var substitution = TypeSubstitution.ForReceiver(receiver);
        var candidates = matching.ConvertAll(candidate => new Applicant<Constructor>(
            candidate, substitution, CallForm.Close(candidate.ParametersList, substitution, arguments, interner, accepts), Targeted: true));
        if(accepts is not null)
        {
            _ = candidates.RemoveAll(candidate => !candidate.Form.Arguments.Index().All(pair => accepts(arguments[pair.Index], pair.Item.Target)));
        }

        return candidates.Count == 0
            ? new OverloadChoice<Constructor> { Selected = null, NoArityMatch = matching.Count == 0, Unresolvable = matching }
            : Rank(candidates, arguments, interner, lambdas: null);
    }

    private static int CompareTargets(IMistType left, IMistType right)
    {
        var narrower = reaches(left, right);
        return narrower == reaches(right, left) ? 0 : narrower ? -1 : 1;

        static bool reaches(IMistType from, IMistType to)
        {
            return ConversionRelation.IsNarrower(from, to)
                || (LiteralBinder.ArrayElementType(from) is { } source && LiteralBinder.ArrayElementType(to) is { } target
                    && reaches(source, target))
                || (from is ITupleType tuple && to is ITupleType other && TypePairs.Tuple(tuple, other, reaches))
                || (from is IFunctionType function && to is IFunctionType slot
                    && TypePairs.InOrder(function.ParameterTypes, slot.ParameterTypes, ConversionRelation.IsIdentity)
                    && (OptionalUnion.IsVoid(slot.ReturnType) || reaches(function.ReturnType, slot.ReturnType)));
        }
    }

    private static OverloadChoice<T> Rank<T>(
        List<Applicant<T>> applicable, IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas)
        where T : class, IOverload
    {
        if(applicable.Count == 1)
        {
            return Winner(applicable[0]);
        }

        var maximal = Maximal(applicable, arguments, interner, lambdas);

        if(ExtensionRanking.HasRival(Methods(maximal), interner)
            && maximal.FindAll(candidate => candidate.Method is not Method method || AdmitsConstraints(method, candidate.Substitution.Extend(method.BlockClosing), interner)) is { Count: > 0 } admitted)
        {
            maximal = admitted;
        }

        var tied = Methods(maximal);
        if(maximal.Count == 1
            || (!AreDistinguishable(tied) && !ExtensionRanking.HasRival(tied, interner) && DefaultOverloads.TiedClosings(tied).Count < 2))
        {
            return Winner(maximal[0]);
        }

        return new OverloadChoice<T> { Selected = null, Ambiguous = tied };
    }

    private static bool IsBetter<T>(
        Applicant<T> left, Applicant<T> right, IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas)
        where T : class, IOverload
    {
        var strictlyBetterSomewhere = false;

        for(var i = 0; i < arguments.Count; i++)
        {
            var leftParameter = left.Form.Arguments[i].Target;
            var rightParameter = right.Form.Arguments[i].Target;
            var comparison = arguments[i] switch
            {
                TupleLiteralExpression tuple => TupleLiteralConversion.Compare(tuple, leftParameter, rightParameter, interner, lambdas),
                UnboundLambdaExpression lambda when lambdas is not null => lambdas.Compare(lambda, leftParameter, rightParameter),
                var argument when left.ReadsEnums => CompareEnumNumbers(argument.Type, leftParameter, rightParameter, interner),
                var argument => CompareConversions(argument.Type, leftParameter, rightParameter),
            };

            if(comparison == 0 && left.Targeted)
            {
                comparison = CompareTargets(leftParameter, rightParameter);
            }

            if(comparison == 0 && (left.ErasesLengths || right.ErasesLengths || left.RetypesArrays))
            {
                comparison = CompareErasures(arguments[i].Type, leftParameter, rightParameter, interner);
            }

            if(comparison > 0)
            {
                return false;
            }

            if(comparison < 0)
            {
                strictlyBetterSomewhere = true;
            }
        }

        return strictlyBetterSomewhere || BeatsOnSignature(left, right, arguments);
    }
}