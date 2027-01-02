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
        var outcome = OverloadRanking.RankAdmitted(
            candidates, new RankedCall<Constructor>(arguments, interner, null, accepts), RankingRelations.Instance);

        return outcome is { Winner: null, Tied.Count: 0 }
            ? new OverloadChoice<Constructor> { Selected = null, NoArityMatch = matching.Count == 0, Unresolvable = matching }
            : Chosen<Constructor>(outcome);
    }

    private static OverloadChoice<T> Rank<T>(
        List<Applicant<T>> applicable, IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas)
        where T : class, IOverload
    {
        return Chosen<T>(OverloadRanking.Rank(applicable, new RankedCall<T>(arguments, interner, lambdas, null), RankingRelations.Instance));
    }

    private static OverloadChoice<T> Chosen<T>(RankedOutcome outcome)
        where T : class, IOverload
    {
        return outcome.Winner is Applicant<T> winner
            ? Winner(winner)
            : new OverloadChoice<T> { Selected = null, Ambiguous = Methods<T>(outcome.Tied) };
    }

    private static List<T> Methods<T>(IReadOnlyList<IRankedApplicant> applicants)
        where T : class, IOverload
    {
        return [.. applicants.Select(applicant => ((Applicant<T>)applicant).Method)];
    }

    private sealed class RankedCall<T>(
        IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas, Func<Expression, IMistType, bool>? accepts) : IRankedCall
        where T : class, IOverload
    {
        public int ArgumentCount => arguments.Count;

        public IMistType ArgumentType(int argument)
        {
            return arguments[argument].Type;
        }

        public bool Accepts(int argument, IMistType target)
        {
            return accepts is null || accepts(arguments[argument], target);
        }

        public int? CompareContextual(int argument, IMistType left, IMistType right)
        {
            return arguments[argument] switch
            {
                TupleLiteralExpression tuple => TupleLiteralConversion.Compare(tuple, left, right, interner, lambdas),
                UnboundLambdaExpression lambda when lambdas is not null => lambdas.Compare(lambda, left, right),
                _ => null,
            };
        }

        public IMistType? EnumNumber(IMistType argument)
        {
            return OverloadResolution.EnumNumber(argument, interner);
        }

        public IMistType Normalized(IMistType written)
        {
            return ConversionClassifier.Normalized(ConversionRelation.Unrefined(written), interner);
        }

        public int CompareForms(IRankedApplicant left, IRankedApplicant right)
        {
            return CallForm.Prefer(((Applicant<T>)left).Form, ((Applicant<T>)right).Form);
        }

        public bool MeetsConstraints(IRankedApplicant applicant)
        {
            return applicant is not Applicant<T> { Method: Method method } candidate
                || AdmitsConstraints(method, candidate.Substitution.Extend(method.BlockClosing), interner);
        }

        public bool HasExtensionRival(IReadOnlyList<IRankedApplicant> tied)
        {
            return ExtensionRanking.HasRival(Methods<T>(tied), interner);
        }

        public bool AreDistinguishable(IReadOnlyList<IRankedApplicant> tied)
        {
            return OverloadResolution.AreDistinguishable(Methods<T>(tied));
        }

        public int ClosingCount(IReadOnlyList<IRankedApplicant> tied)
        {
            return DefaultOverloads.TiedClosings(Methods<T>(tied)).Count;
        }
    }
}