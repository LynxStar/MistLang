using System.Text.RegularExpressions;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

internal enum RefinementStatus
{
    Unproven,
    Proven,
    RefusedDeclaration,
    Violated,
}

internal static class LiteralPredicates
{
    internal static readonly TimeSpan MatchLimit = TimeSpan.FromMilliseconds(100);

    public static bool Applies(IMistType target)
    {
        return Applies(Requirement.Unrefined(target).FullyQualifiedName);
    }

    internal static bool Applies(string name)
    {
        return name == WellKnownTypes.String.FullyQualifiedName || name == WellKnownTypes.Single.FullyQualifiedName
            || name == WellKnownTypes.Double.FullyQualifiedName || name == WellKnownTypes.Decimal.FullyQualifiedName;
    }

    public static bool IsRefused(IMistType target)
    {
        return Requirement.Refined(target) is RefinedType refined
            && (refined.Predicate is null || Comparability.IsRefused(refined) || RegexSyntax.Malformed(refined.Predicate).Any()
                || IsRefused(refined.BaseType));
    }

    public static bool Satisfied(IMistType target, IMistType source, LiteralValue? value, Expression? expression)
    {
        return Satisfied(target, source, value, expression, MatchLimit);
    }

    internal static bool Satisfied(IMistType target, IMistType source, LiteralValue? value, Expression? expression, TimeSpan matchLimit)
    {
        return Judge(target, source, value, expression, matchLimit) is RefinementStatus.RefusedDeclaration or RefinementStatus.Proven;
    }

    internal static RefinementStatus Judge(IMistType target, IMistType source, LiteralValue? value, Expression? expression, TimeSpan matchLimit)
    {
        if(IsRefused(target))
        {
            return RefinementStatus.RefusedDeclaration;
        }

        return Decide(target, value, matchLimit) switch
        {
            true => RefinementStatus.Proven,
            false => RefinementStatus.Violated,
            null when Requirement.TrustsResultType(expression) && ReferenceEquals(Requirement.Refined(source), Requirement.Refined(target)) => RefinementStatus.Proven,
            _ => RefinementStatus.Unproven,
        };
    }

    public static bool? Decide(IMistType target, LiteralValue? value)
    {
        return Decide(target, value, MatchLimit);
    }

    internal static bool? Decide(IMistType target, LiteralValue? value, TimeSpan matchLimit)
    {
        if(value is null || (value.Value is double number && !double.IsFinite(number))
            || (value.Value is float single && !float.IsFinite(single)))
        {
            return null;
        }

        return target switch
        {
            TypeAlias { AliasedType: { } aliased } => Decide(aliased, value, matchLimit),
            RefinedType refined when value.ConvertedTo(refined.BaseType) is { } converted =>
                DecideBase(refined.BaseType, converted, matchLimit) & Decide(refined.Predicate, converted, matchLimit),
            _ => null,
        };
    }

    private static bool? DecideBase(IMistType type, LiteralValue value, TimeSpan matchLimit)
    {
        return Requirement.Refined(type) is null ? true : Decide(type, value, matchLimit);
    }

    internal static bool? Decide(Pattern? predicate, LiteralValue value, TimeSpan matchLimit)
    {
        return predicate switch
        {
            ComparisonPattern comparison when Comparability.Misordered(comparison) is null => Compare(value, comparison),
            RegexPattern regex when value.Value is string input => Match(input, regex.Pattern, matchLimit),
            ConjunctionPattern conjunction => All(conjunction.Operands.Select(operand => Decide(operand, value, matchLimit))),
            DisjunctionPattern disjunction => Any(disjunction.Operands.Select(operand => Decide(operand, value, matchLimit))),
            NegatedPattern negated => Decide(negated.Operand, value, matchLimit) is { } inner ? !inner : null,
            TypeTestPattern { Refinement: { } refinement } => Decide(refinement, value, matchLimit),
            CatchAllPattern => true,
            _ => null,
        };
    }

    private static bool? Compare(LiteralValue value, ComparisonPattern comparison)
    {
        var bound = LiteralValue.Of(comparison.Bound);

        if(bound is null)
        {
            return null;
        }

        if(value.Value is string text)
        {
            return comparison.Kind == ComparisonKind.Equal && bound.Value is string other ? StringComparer.Ordinal.Equals(text, other) : null;
        }

        var limit = bound.ConvertedTo(comparison.NarrowedType);

        if(value.Value is float && bound.Value is double && value.ConvertedTo(comparison.Bound.Type) is { } promoted)
        {
            value = promoted;
            limit = bound;
        }

        if(limit is null)
        {
            return null;
        }

        var order = (value.Value, limit.Value) switch
        {
            (float left, float right) => (int?)left.CompareTo(right),
            (double left, double right) => left.CompareTo(right),
            (decimal left, decimal right) => left.CompareTo(right),
            _ => null,
        };

        return order is { } compared ? comparison.Kind switch
        {
            ComparisonKind.Equal => compared == 0,
            ComparisonKind.LessThan => compared < 0,
            ComparisonKind.LessThanOrEqual => compared <= 0,
            ComparisonKind.GreaterThan => compared > 0,
            ComparisonKind.GreaterThanOrEqual => compared >= 0,
            _ => null,
        } : null;
    }

    private static bool? Match(string input, string body, TimeSpan matchLimit)
    {
        if(LiteralValue.Decoded(body) is not { } pattern || RegexSyntax.ErrorIn(pattern) is not null)
        {
            return null;
        }

        // The timeout bounds compiler work; options and anchoring retain the emitted runtime test's semantics.
        try
        {
            if(Regex.IsMatch(pattern, @"\(\?[imnsx-]*i", RegexOptions.CultureInvariant, matchLimit))
            {
                return null;
            }

            return Regex.IsMatch(input, RegexSyntax.Start + pattern + RegexSyntax.End, RegexOptions.None, matchLimit);
        }
        catch(ArgumentException)
        {
            return null;
        }
        catch(RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static bool? All(IEnumerable<bool?> operands)
    {
        bool? result = true;
        foreach(var operand in operands)
        {
            result &= operand;
            if(result == false)
            {
                break;
            }
        }

        return result;
    }

    private static bool? Any(IEnumerable<bool?> operands)
    {
        bool? result = false;
        foreach(var operand in operands)
        {
            result |= operand;
            if(result == true)
            {
                break;
            }
        }

        return result;
    }
}