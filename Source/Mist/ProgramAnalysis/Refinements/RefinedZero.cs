using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// Defaultability supplies the base default without checking the predicate, so storage needs a separate
/// proof. An intrinsic's zero, an enum's marked variant and a struct's fields that start from their own defaults are
/// decidable here; a class default and a field a declaration gives a value are not.
/// </summary>
internal static class RefinedZero
{
    public static bool IsAdmitted(IMistType type)
    {
        return IsAdmitted(type, LiteralPredicates.MatchLimit);
    }

    internal static bool IsAdmitted(IMistType type, TimeSpan matchLimit)
    {
        return Decide(type, matchLimit) == true;
    }

    public static bool? Decide(IMistType type)
    {
        return Decide(type, LiteralPredicates.MatchLimit);
    }

    private static bool? Decide(IMistType type, TimeSpan matchLimit)
    {
        if(Requirement.Refined(type) is not RefinedType refined)
        {
            return true;
        }

        var narrowed = Requirement.Unrefined(type);
        if(narrowed is not ConcreteType { IsIntrinsic: true } unrefined)
        {
            return Decide(refined.BaseType, matchLimit) & Holds(refined.Predicate, narrowed);
        }

        if(LiteralPredicates.Applies(type))
        {
            return LiteralPredicates.Decide(type, Zero(unrefined.FullyQualifiedName), matchLimit);
        }

        return Requirement.OfType(type) is { Bounds.Length: 0 } required ? required.Values.Contains(0) : null;
    }

    private static bool? Holds(Pattern? predicate, IMistType type)
    {
        return predicate switch
        {
            CatchAllPattern => true,
            ConjunctionPattern all => all.Operands.Aggregate((bool?)true, (held, operand) => held & Holds(operand, type)),
            DisjunctionPattern any => any.Operands.Aggregate((bool?)false, (held, operand) => held | Holds(operand, type)),
            NegatedPattern negated => !Holds(negated.Operand, type),
            TypeTestPattern { Refinement: { } refinement } => Holds(refinement, type),
            PropertyPattern { TypeTest: null } pattern => pattern.Subpatterns.Aggregate((bool?)true, (held, part) => held & Holds(part, type)),
            ComparisonPattern comparison when EnumClosings.Declared(type) is { } declared => Holds(comparison, declared),
            ComparisonPattern when type is ConcreteType { IsIntrinsic: true } => Holds(predicate, type.FullyQualifiedName),
            _ => null,
        };
    }

    private static bool? Holds(ComparisonPattern comparison, EnumType type)
    {
        if(type.MembersList.Find(member => member.IsDefault) is not { } marked)
        {
            return null;
        }

        if(comparison is { Kind: ComparisonKind.Equal, Bound: MemberAccessExpression { Member: EnumMemberResult { Member: var named } } } && ReferenceEquals(named, marked))
        {
            return true;
        }

        if(EnumConstants.Of(type, marked) is { } number && Requirement.Of(comparison) is { Bounds.Length: 0 } required)
        {
            return required.Values.Contains(number);
        }

        return comparison is { Kind: ComparisonKind.Equal, Bound: MemberAccessExpression { Member: EnumMemberResult { Member.Value: LiteralExpression } } }
            && marked.Value is LiteralExpression ? false : null;
    }

    private static bool? Holds(PropertySubpattern part, IMistType type)
    {
        var owner = Defaultability.DeclarationOf(type) as StructType;
        var slot = owner is null ? null : InstanceStorage.Of(owner).FirstOrDefault(slot => slot.Name == part.MemberName);
        return slot is not null && Defaultability.StartsFromZero(owner!, slot) ? Holds(part.Pattern, part.MemberType) : null;
    }

    private static bool? Holds(Pattern predicate, string primitive)
    {
        var zero = Zero(primitive);
        return LiteralPredicates.Applies(primitive) ? LiteralPredicates.Decide(predicate, zero, LiteralPredicates.MatchLimit)
            : Requirement.Of(predicate) is { Bounds.Length: 0 } required ? required.Values.Contains(0) : null;
    }

    private static LiteralValue Zero(string name)
    {
        if(name == WellKnownTypes.String.FullyQualifiedName)
        {
            return new LiteralValue("", name);
        }

        if(name == WellKnownTypes.Single.FullyQualifiedName)
        {
            return new LiteralValue(0f, name);
        }

        return name == WellKnownTypes.Decimal.FullyQualifiedName ? new LiteralValue(0m, name) : new LiteralValue(0d, name);
    }
}