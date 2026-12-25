using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    private static List<Applicant<T>> WithoutDeferred<T>(
        List<Applicant<T>> closed, IReadOnlyList<Expression> arguments, TypeInterner interner, Predicate<Applicant<T>> isApplicable)
        where T : class, IOverload
    {
        var deferred = closed.FindAll(candidate => candidate.Method is Method method
            && DefersToOthers(method, candidate.Substitution, closed.Select(rival => ((IOverload)rival.Method, rival.Substitution)), interner));
        var others = deferred.Count == 0 ? closed : [.. closed.Except(deferred)];
        return others.Exists(isApplicable) || (deferred.Count > 0 && others is [var only] && takes(only)) ? others : closed;

        bool takes(Applicant<T> lone)
        {
            return arguments.Index().All(argument => Assignability.Judge(argument.Item, ParameterType(lone, argument.Index, arguments, interner), interner) is null);
        }
    }

    /// <summary>
    /// Whether a Mist enum meets the method's <c>Enum</c> bound where overloads are apart in their constraints. Any other
    /// overload that takes the call is chosen first; without this, a second one bounded by <c>struct</c> would tie with it.
    /// </summary>
    internal static bool DefersToOthers(
        Method method, TypeSubstitution substitution, IEnumerable<(IOverload Method, TypeSubstitution Substitution)> candidates, TypeInterner interner)
    {
        return BindsMistEnum(method, substitution, interner)
            && (method.ConstraintOverloadName is not null || method.EnclosingConditions.Count > 0
                || candidates.Any(rival => (InheritedConditions.SetApart(method, rival.Method) || InheritedConditions.ApartFromDefault(method, rival.Method))
                    && OverloadSignature.Of(method, substitution, interner) == OverloadSignature.Of(rival.Method, rival.Substitution, interner)));
    }

    private static bool BindsMistEnum(Method method, TypeSubstitution substitution, TypeInterner interner)
    {
        return MistEnumBounds(method, substitution, interner).Any();
    }

    private static EnumBoundRefusal? RefusedGroup<T>(
        IEnumerable<Applicant<T>> candidates, IReadOnlyList<Expression> arguments, Predicate<Applicant<T>> fitsOtherwise,
        TypeInterner interner, Func<IMistType, IMistType>? constructTask)
        where T : class, IOverload
    {
        return arguments.Any(argument => argument is MethodGroupExpression)
            ? candidates.Where(candidate => fitsOtherwise(candidate))
                .SelectMany(candidate => arguments.Index().Select(argument => argument.Item is MethodGroupExpression group
                    ? MethodGroupConversion.RefusedEnum(group, ParameterType(candidate, argument.Index, arguments, interner), interner, constructTask)
                    : null))
                .FirstOrDefault(refusal => refusal is not null)
            : null;
    }

    internal static EnumBoundRefusal? RefusedEnum(Method method, TypeSubstitution substitution, TypeInterner interner)
    {
        return MistEnumBounds(method, substitution, interner)
            .Select(each => ConstraintAnalyzer.WhyNot(each.Argument, each.Bound) is { } reason
                ? new EnumBoundRefusal(each.Argument, each.Bound.ConstraintType, each.Parameter, reason)
                : null)
            .FirstOrDefault(refusal => refusal is not null);
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument, TypeConstraint Bound)> MistEnumBounds(
        Method method, TypeSubstitution substitution, TypeInterner interner)
    {
        return from parameter in method.TypeParametersList.Concat(method.EnclosingConditions)
               let argument = substitution.Apply(parameter.EnclosingParameter ?? parameter, interner)
               from bound in parameter.ConstraintsList.OfType<TypeConstraint>()
               where ConstraintAnalyzer.IsMistEnumBase(argument, bound.ConstraintType)
               select (parameter, argument, bound);
    }
}