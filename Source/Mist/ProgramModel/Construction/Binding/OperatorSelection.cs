using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record OperatorChoice(IMistType? Type, ClosedOperator? Selected, IReadOnlyList<ClosedOperator> Tied)
{
    public static readonly OperatorChoice None = new(null, null, []);

    public static OperatorChoice Typed(IMistType? type)
    {
        return new OperatorChoice(type, null, []);
    }
}

/// <summary>
/// Chosen as a call chooses its overload (standard-library Requirement 6.3). Candidates are closed through
/// the construction each was found on and the base clauses walked to reach it; one declaration found through
/// both operands on one construction is one candidate, not a tie with itself. An integer constant reaches a
/// narrower integral parameter only of a declared operator (method-overloading Requirement 3.7), not of an
/// intrinsic one: that is the target's own arithmetic, which promotes the constant with its type, so a byte
/// plus 1 stays Int32's sum rather than Byte's. Several left unbeaten are a tie for the operator rule to
/// report, never a choice, except that a declaration repeating another's signature in one type is answered by
/// the first, the repeat being refused where it is written.
/// </summary>
internal static class OperatorSelection
{
    public static (ClosedOperator? Selected, IReadOnlyList<ClosedOperator> Tied) Select(
        OperatorKind kind, IReadOnlyList<IMistType> operands, IReadOnlyList<Int128?>? constants, TypeInterner? interner, IMistType? declaredBy = null)
    {
        var applicable = operands
            .SelectMany(operand => DeclaredOn(operand, kind, operands.Count, interner))
            .Where(candidate => declaredBy is null || ReferenceEquals((candidate.Owner as ConstructedType)?.Definition ?? candidate.Owner, declaredBy))
            .DistinctBy(candidate => (candidate.Declaration, candidate.Owner.FullyQualifiedName))
            .Select(candidate => Close(candidate, operands, interner))
            .OfType<ClosedOperator>()
            .Where(candidate => Applies(candidate, operands, constants))
            .ToList();

        var unbeaten = applicable.FindAll(candidate => !applicable.Exists(
            other => !ReferenceEquals(other, candidate) && Beats(other, candidate, operands)));

        var distinct = unbeaten.DistinctBy(candidate => (
            OverloadSignature.TypeOf(candidate.Owner), OverloadSignature.Of(candidate.Declaration, TypeSubstitution.Empty, null)));

        return distinct.Count() == 1 ? (unbeaten[0], []) : (null, unbeaten);
    }

    public static IEnumerable<ClosedOperator> DeclaredOn(IMistType operand, OperatorKind kind, int arity, TypeInterner? interner)
    {
        // A Result composition overload (exceptions Requirement 4) is reached ONLY through a Result
        // operand's payload type, never through the payload type standing alone: a numeric type cannot
        // carry a working generic Result operator, so Standard declares the concrete ones on the payload,
        // and surfacing them for a bare numeric operand (or a newtype over it) would make an ordinary
        // `n % 2` ambiguous against the intrinsic operator. User declarations keep ordinary lookup.
        if(ResultTypes.Of(operand) is { Success: { } payload })
        {
            foreach(var inherited in OperatorsOf(payload, kind, arity, interner, admitComposition: true))
            {
                yield return inherited;
            }
        }

        var underlying = OperatorAdmissibility.Underlying(operand);
        if(underlying is TypeParameter parameter)
        {
            foreach(var candidate in Constrained(parameter, kind, arity, interner))
            {
                yield return candidate;
            }

            yield break;
        }

        foreach(var declared in OperatorsOf(underlying, kind, arity, interner, admitComposition: false))
        {
            yield return declared;
        }
    }

    private static IEnumerable<ClosedOperator> Constrained(
        TypeParameter parameter, OperatorKind kind, int arity, TypeInterner? interner)
    {
        var constraints = ConstraintsOf(parameter, new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance)).ToArray();
        foreach(var constraint in constraints)
        {
            if(constraint is ClassType or ConstructedType { Definition: ClassType })
            {
                foreach(var candidate in OperatorsOf(constraint, kind, arity, interner, admitComposition: false))
                {
                    yield return candidate;
                }
            }
        }

        if(kind is not (OperatorKind.EqualEqual or OperatorKind.NotEqual))
        {
            yield break;
        }

        foreach(var (owner, _, _) in AbstractInheritance.Reached(constraints, interner))
        {
            foreach(var candidate in OperatorsOf(owner, kind, arity, interner, admitComposition: false))
            {
                if(candidate.Declaration.UsesConstrainedDispatch)
                {
                    yield return candidate;
                }
            }
        }
    }

    private static IEnumerable<IMistType> ConstraintsOf(TypeParameter parameter, HashSet<TypeParameter> seen)
    {
        if(!seen.Add(parameter))
        {
            yield break;
        }

        foreach(var constraint in parameter.ConstraintsList.OfType<TypeConstraint>())
        {
            var type = OperatorAdmissibility.Underlying(constraint.ConstraintType);
            if(type is TypeParameter parent)
            {
                foreach(var inherited in ConstraintsOf(parent, seen))
                {
                    yield return inherited;
                }
            }
            else
            {
                yield return type;
            }
        }
    }

    private static IEnumerable<ClosedOperator> OperatorsOf(
        IMistType operand, OperatorKind kind, int arity, TypeInterner? interner, bool admitComposition)
    {
        var visited = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var closing = TypeSubstitution.Empty;

        for(var owner = OperatorAdmissibility.Underlying(operand); owner is not null;)
        {
            if((owner is ConstructedType constructed ? constructed.Definition : owner) is not MemberType definition || !visited.Add(definition))
            {
                yield break;
            }

            closing = closing.Extend(TypeSubstitution.ForReceiver(owner as ConstructedType));

            foreach(var declared in definition.OperatorsList)
            {
                if(declared.Kind != kind || declared.ParametersList.Count != arity)
                {
                    continue;
                }

                var parameterTypes = declared.ParametersList.Select(parameter => closing.Apply(parameter.Type, interner)).ToArray();

                if(!admitComposition && OperatorAdmissibility.IsNumeric(definition)
                    && Array.Exists(parameterTypes, type => ResultTypes.Of(type) is not null))
                {
                    continue;
                }

                yield return new ClosedOperator(declared, owner, closing, parameterTypes, closing.Apply(declared.ReturnType, interner));
            }

            owner = definition is ConcreteType { BaseType: { } baseType } ? closing.Apply(baseType, interner) : null;
        }
    }

    public static string Describe(ClosedOperator candidate)
    {
        var parameters = string.Join(", ", candidate.ParameterTypes.Select(TypeDisplay.Diagnostic));

        return $"{TypeDisplay.Diagnostic(candidate.Owner)}.operator {candidate.Declaration.Symbol}({parameters})";
    }

    public static IReadOnlyList<string> DescribeTied(IReadOnlyList<ClosedOperator> tied)
    {
        var closed = tied.Select(Describe).ToList();

        return closed.Distinct(StringComparer.Ordinal).Count() == closed.Count ? closed : [.. tied.Select(DescribeDeclared)];
    }

    private static string DescribeDeclared(ClosedOperator candidate)
    {
        var owner = candidate.Owner is ConstructedType constructed ? constructed.Definition : candidate.Owner;
        var parameters = string.Join(", ", candidate.Declaration.ParametersList.Select(parameter => TypeDisplay.QualifiedMist(parameter.Type, null)));

        return $"{TypeDisplay.QualifiedMist(owner, null)}.operator {candidate.Declaration.Symbol}({parameters})";
    }

    private static ClosedOperator? Close(ClosedOperator candidate, IReadOnlyList<IMistType> operands, TypeInterner? interner)
    {
        var declaration = candidate.Declaration;
        if(declaration.TypeParametersList.Count == 0)
        {
            return candidate;
        }

        if(interner is null || declaration.DeclarationNode is not { } node)
        {
            return null;
        }

        var arguments = operands.Select(type => (Expression)new LiteralExpression(node, null, type)).ToArray();
        var inferred = TypeArgumentInference.Infer(declaration, arguments, candidate.Closing, interner, null, out _);
        var closing = candidate.Closing.Extend(TypeSubstitution.ForMethod(declaration, inferred));
        if(closing.Unbound(declaration.TypeParametersList).Count > 0
            || declaration.TypeParametersList.Any(parameter => parameter.ConstraintsList.OfType<TypeConstraint>().Any(
                constraint => !ConstraintFits(closing.Apply(parameter, interner), closing.Apply(constraint.ConstraintType, interner), interner))))
        {
            return null;
        }

        return candidate with
        {
            Closing = closing,
            ParameterTypes = declaration.ParametersList.Select(parameter => closing.Apply(parameter.Type, interner)).ToArray(),
            ReturnType = closing.Apply(declaration.ReturnType, interner),
        };
    }

    private static bool ConstraintFits(IMistType from, IMistType to, TypeInterner interner)
    {
        return ConversionClassifier.Classify(from, to, interner) is ConversionKind.Identity
            || (ConversionClassifier.IsFree(from, to, interner) && ResultTypes.Fits(from, to, interner));
    }

    private static bool Applies(ClosedOperator candidate, IReadOnlyList<IMistType> operands, IReadOnlyList<Int128?>? constants)
    {
        var requiresImplicitConversion = candidate.Declaration.UsesConstrainedDispatch
            || candidate.Declaration.Kind is OperatorKind.EqualEqual or OperatorKind.NotEqual;

        for(var i = 0; i < operands.Count; i++)
        {
            var parameter = candidate.ParameterTypes[i];
            var constant = constants is not null && i < constants.Count ? constants[i] : null;

            var accepts = requiresImplicitConversion || operands[i] is TypeParameter
                ? ConversionClassifier.IsImplicit(operands[i], parameter, interner: null)
                : OperatorAdmissibility.Accepts(parameter, operands[i]);

            if(!accepts
                && !(constant is { } value && !candidate.Declaration.Modifiers.IsIntrinsic && ConstantConversion.Fits(value, operands[i], parameter)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Beats(ClosedOperator left, ClosedOperator right, IReadOnlyList<IMistType> operands)
    {
        var strictlyBetterSomewhere = false;
        var identical = true;

        for(var i = 0; i < operands.Count; i++)
        {
            var comparison = OverloadResolution.CompareConversions(operands[i], left.ParameterTypes[i], right.ParameterTypes[i]);

            if(comparison > 0)
            {
                return false;
            }

            strictlyBetterSomewhere |= comparison < 0;
            identical &= ConversionRelation.IsIdentity(left.ParameterTypes[i], right.ParameterTypes[i]);
        }

        return strictlyBetterSomewhere
            || (identical && OverloadResolution.MoreSpecificSignature(left.Declaration, right.Declaration, operands.Count));
    }
}