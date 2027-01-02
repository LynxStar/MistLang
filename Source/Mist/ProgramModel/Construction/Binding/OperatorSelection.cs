using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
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
        var site = new OperatorSite(operands, constants, interner);
        var candidates = new OperatorCandidates(operands, declaredBy, site, RankingRelations.Instance);
        foreach(var operand in operands)
        {
            foreach(var candidate in DeclaredOn(operand, kind, operands.Count, interner))
            {
                candidates.Add(candidate);
            }
        }

        var outcome = candidates.Decide();
        return ((ClosedOperator?)outcome.Winner, outcome.Tied.Count == 0 ? [] : outcome.Tied.Cast<ClosedOperator>().ToArray());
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
        var parameters = string.Join(", ", candidate.ParameterTypes.Select(TypeDisplay.Mist));

        return $"{TypeDisplay.Mist(candidate.Owner)}.operator {candidate.Declaration.Symbol}({parameters})";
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

    private sealed class OperatorSite(
        IReadOnlyList<IMistType> operands, IReadOnlyList<Int128?>? constants, TypeInterner? interner) : IOperatorSite
    {
        public IOperatorCandidate? Close(IOperatorCandidate candidate)
        {
            return OperatorSelection.Close((ClosedOperator)candidate, operands, interner);
        }

        public bool IsImplicit(IMistType operand, IMistType target)
        {
            return ConversionClassifier.IsImplicit(operand, target, interner: null);
        }

        public bool Accepts(IMistType target, IMistType operand)
        {
            return OperatorAdmissibility.Accepts(target, operand);
        }

        public bool ConstantFits(int index, IMistType target)
        {
            return constants is not null && index < constants.Count && constants[index] is { } value
                && ConstantConversion.Fits(value, operands[index], target);
        }

        public bool MoreSpecific(IOperator left, IOperator right)
        {
            return OverloadResolution.MoreSpecificSignature((Operator)left, (Operator)right, operands.Count);
        }
    }
}