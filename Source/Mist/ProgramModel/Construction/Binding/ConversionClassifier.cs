using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ConversionKind
{
    Identity,
    Implicit,
    Explicit,
    None,
    Unclassified,
}

/// <summary>
/// Which conversion takes a value of one type to another, answered for every pair so that a rule may
/// REFUSE on it. The sibling of <see cref="ConversionRelation"/> rather than its replacement: overload
/// selection needs a relation that narrows and ranks without refusing, and the kinds that relation
/// declines are exactly the rules stated here.
/// <para>
/// A constructed type reaches the bases of its definition with its own arguments substituted in; there
/// is no variance beyond the covariance to <c>unknown</c> the relation already states. A type parameter is
/// within its own type constraints and nothing below them. A refinement is within its base, and the
/// base reaches it only explicitly, its predicate being the refinement prover's to discharge rather than
/// this classification's. A dependent value classifies as the type it is a value of. An enum is within
/// the type <see cref="EnumClosings.Underlying"/> gives it, and is reached explicitly from whatever reaches that
/// type implicitly, a cast to it being a call whose argument is the underlying value
/// (see <see cref="Model.Expressions.CastExpression"/>).
/// A newtype and its source reach each other only explicitly. Those are the conversions the emitter
/// spells as operators, stated here because the model declares none. A constructed type whose argument is
/// an unknown value of some domain takes any value of that domain in the slot, so a sized array is within
/// the unsized one; and a structural function type and a CLR delegate with the same Invoke shape are each
/// within the other, the two being one type that emission alone tells apart.
/// </para>
/// <para>
/// UNCLASSIFIED is not a fifth kind of conversion. It answers for a sentinel standing in for a failure or
/// a gap -- an error type, a CLR type the projection skipped -- where there is no type to classify, and a
/// rule refusing on it would be complaining about the compiler rather than the program.
/// </para>
/// </summary>
internal static partial class ConversionClassifier
{
    public static ConversionKind Classify(IMistType from, IMistType to, TypeInterner? interner = null)
    {
        from = Normalized(from, interner);
        to = Normalized(to, interner);

        var kind = ImplicitKind(from, to, interner);

        return kind == ConversionKind.None && !TypeIdentity.HasQualification(from) && !TypeIdentity.HasQualification(to)
            && (CallsAnOperator(from, to, interner) || ExplicitByDeclaration(from, to))
            ? ConversionKind.Explicit
            : kind
            ;
    }

    public static bool IsImplicit(IMistType from, IMistType to, TypeInterner? interner)
    {
        return ImplicitKind(Normalized(from, interner), Normalized(to, interner), interner) != ConversionKind.None;
    }

    public static ConversionKind ClassifyBuiltInCast(IMistType from, IMistType to, TypeInterner? interner)
    {
        from = Normalized(from, interner);
        to = Normalized(to, interner);

        if(EnumClosings.CopyParameter(from, to) is not null)
        {
            return ConversionKind.Explicit;
        }

        if(PackedEnumNumbers.Of(from, to) is { HasFlagBacking: false })
        {
            return PackedEnumNumbers.Refusal(from, to) is null ? ConversionKind.Explicit : ConversionKind.None;
        }

        var kind = ImplicitKind(from, to, interner, directOnly: true);

        return kind == ConversionKind.None && ExplicitByDeclaration(from, to) ? ConversionKind.Explicit : kind;
    }

    public static bool IsFree(IMistType from, IMistType to, TypeInterner? interner)
    {
        from = Normalized(from, interner);
        to = Normalized(to, interner);

        return !IsSentinel(from) && !IsSentinel(to) && (Same(from, to) || Within(from, to, []) || CarriesRefinement(from, to));
    }

    public static IMistType Normalized(IMistType type, TypeInterner? interner)
    {
        return Normalize(interner is null ? type : AliasTransparency.Expand(type, interner));
    }

    private static ConversionKind ImplicitKind(IMistType from, IMistType to, TypeInterner? interner, bool directOnly = false)
    {
        if(IsSentinel(from) || IsSentinel(to))
        {
            return ConversionKind.Unclassified;
        }

        if(Same(from, to))
        {
            return ConversionKind.Identity;
        }

        if(TypeIdentity.HasQualification(from) || TypeIdentity.HasQualification(to))
        {
            return Within(from, to, []) ? ConversionKind.Implicit : ConversionKind.None;
        }

        if(ResultTypes.Of(from) is not null && ResultTypes.Of(to) is not null)
        {
            return ConversionKind.None;
        }

        return Within(from, to, []) || CarriesRefinement(from, to) || (!directOnly
            && (ResultTypes.Of(to)?.Select(from, interner) is not null || CastOperatorSelection.Implicit(from, to, interner).Count > 0))
            ? ConversionKind.Implicit
            : ConversionKind.None
            ;
    }

    private static bool CallsAnOperator(IMistType from, IMistType to, TypeInterner? interner)
    {
        return CastOperatorSelection.Best(from, to, interner) is [var called]
            && CastOperatorSelection.ReachesAsArgument(from, called.Parameter, interner);
    }

    private static IMistType Normalize(IMistType type)
    {
        return type switch
        {
            INamedTupleType named => named.Underlying,
            TypeAlias { AliasedType: { } aliased } => Normalize(aliased),
            LiftedType lifted => Normalize(lifted.Type),
            UnknownValueType value => Normalize(value.Domain),
            CapturedValue captured => Normalize(captured.Domain),
            ParameterValue held => Normalize(held.Domain),
            _ => type,
        };
    }

    private static bool IsSentinel(IMistType type)
    {
        return type is ErrorType or NotProjectedType or MethodGroupType;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || (left is TypeParameter parameter && parameter.IsSameParameter(right)) || ConversionRelation.IsIdentity(left, right);
    }

    private static bool Within(IMistType from, IMistType to, HashSet<string> visited)
    {
        if(TypeIdentity.HasQualification(from) || TypeIdentity.HasQualification(to))
        {
            return ConversionRelation.IsWithin(from, to) || AgreesUpToUnknownValues(from, to) || AgreesUpToProof(from, to)
                || (from is TypeParameter parameter && Bounds(parameter).Any(bound => visited.Add(bound.FullyQualifiedName) && Reaches(bound, to, visited)));
        }

        if(ConversionRelation.IsWithin(from, to) || AgreesUpToUnknownValues(from, to) || AgreesUpToProof(from, to) || CrossesDelegateShape(from, to))
        {
            return true;
        }

        // A fresh visited set per constituent: a type visited toward one target may still reach another.
        if(to is UnionType union
            && ConversionRelation.CloneSourceOf(from) is null
            && (union.Constituents.Any(constituent => Reaches(from, constituent, [])) || TupleConstituents.Entered(union, from) is not null))
        {
            return true;
        }

        var wider = from switch
        {
            TypeParameter parameter => Bounds(parameter)
                .Concat(parameter.Domain is { } domain ? new IMistType[] { domain } : []),
            RefinedType refined => [refined.BaseType],
            _ when EnumClosings.CopySource(from) is { } source => [source, .. ConversionRelation.Bases(from)],
            _ when EnumClosings.Underlying(from) is { } underlying => [underlying, .. ConversionRelation.Bases(from)],
            _ => ConversionRelation.Bases(from),
        };

        foreach(var candidate in wider)
        {
            if(visited.Add(candidate.FullyQualifiedName) && Reaches(candidate, to, visited))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A tuple whose element is a refinement converts to one whose slot is a union holding that refinement. A union with
    /// another tuple that could take the value is declined, since C# would choose between them by the refinement's base.
    /// </summary>
    private static bool CarriesRefinement(IMistType from, IMistType to, bool widens = false)
    {
        from = Normalize(from);
        to = Normalize(to);

        return (from, to) switch
        {
            (ITupleType, UnionType union) => union.Constituents.Where(constituent => Takes(from, constituent)).ToList() is [var only]
                && CarriesRefinement(from, only, widens),
            (ITupleType source, ITupleType target) => source.ElementTypes.Count == target.ElementTypes.Count
                && source.ElementTypes.Zip(target.ElementTypes).All(pair => EntersSlot(pair.First, pair.Second, widens)),
            (UnionType source, UnionType target) when widens => OptionalUnion.InnerType(source) is { } present && OptionalUnion.ContainsVoid(target)
                && CarriesRefinement(present, target, widens),
            _ => false,
        };
    }

    public static bool ConvertsByRefinement(IMistType from, IMistType to, TypeInterner interner)
    {
        from = Normalized(from, interner);
        to = Normalized(to, interner);

        return !Within(from, to, []) && CarriesRefinement(from, to);
    }

    /// <summary>
    /// A tuple value whose refined elements each convert to the slot at their position, to a base as much as to a union
    /// holding the refinement. Asked where a value enters a slot already chosen and left out of
    /// <see cref="Classify"/>, since overloads, declared conversions and common types are chosen by that.
    /// </summary>
    public static bool WidensRefinement(IMistType from, IMistType to, TypeInterner? interner)
    {
        return CarriesRefinement(Normalized(from, interner), Normalized(to, interner), widens: true);
    }

    private static bool Takes(IMistType from, IMistType to)
    {
        return Reaches(from, to, []) || ((Normalize(from), Normalize(to)) switch
        {
            (ITupleType, UnionType union) => union.Constituents.Any(constituent => Takes(from, constituent)),
            (ITupleType source, ITupleType target) => source.ElementTypes.Count == target.ElementTypes.Count
                && source.ElementTypes.Zip(target.ElementTypes).All(pair => Takes(pair.First, pair.Second)),
            _ => false,
        });
    }

    private static bool EntersSlot(IMistType element, IMistType slot, bool widens)
    {
        return Same(element, slot) || ConversionRelation.IsWithin(element, slot) || CarriesRefinement(element, slot, widens)
            || (Normalize(element) is RefinedType refined && (widens ? Reaches(refined, slot, []) : Normalize(slot) is UnionType union
                && union.Constituents.Any(constituent => ReferenceEquals(Normalize(constituent), refined))));
    }

    private static IEnumerable<IMistType> Bounds(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType);
    }

    public static ITupleType? EnteredTuple(IMistType from, UnionType union)
    {
        return union.Constituents.Any(constituent => Reaches(from, constituent, [])) ? null : TupleConstituents.Entered(union, from);
    }

    private static bool Reaches(IMistType from, IMistType to, HashSet<string> visited)
    {
        from = Normalize(from);

        return Same(from, to) || Within(from, to, visited);
    }

    public static bool AgreesUpToUnknownValues(IMistType from, IMistType to)
    {
        if(from is not ConstructedType source
            || to is not ConstructedType target
            || !Same(source.Definition, target.Definition)
            || source.TypeArguments.Count != target.TypeArguments.Count)
        {
            return false;
        }

        for(var i = 0; i < source.TypeArguments.Count; i++)
        {
            var argument = source.TypeArguments[i];
            var slot = target.TypeArguments[i];

            if(!Same(argument, slot)
                && !ErasesDependentValue(argument, slot, target.Definition, i)
                && !AgreesUpToUnknownValues(argument, slot))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Two closings of one definition that differ only where Stage 5 can still prove them one type: a
    /// dependent slot whose two values are not both literals. Admitted here and proven by
    /// <c>SlotIdentity</c>, because the binder sees no facts. A value held as an abstract closed with
    /// <c>unknown</c> holds one of its object's closings, so its slot is proven as a class's is (Requirement 11.5).
    /// </summary>
    public static bool AgreesUpToProof(IMistType from, IMistType to)
    {
        if(from is not ConstructedType source
            || to is not ConstructedType target
            || !Same(source.Definition, target.Definition)
            || source.TypeArguments.Count != target.TypeArguments.Count)
        {
            return false;
        }

        for(var i = 0; i < source.TypeArguments.Count; i++)
        {
            var argument = source.TypeArguments[i];
            var slot = target.TypeArguments[i];

            if(!Same(argument, slot)
                && !ErasesDependentValue(argument, slot, target.Definition, i)
                && !AgreesUpToUnknownValues(argument, slot)
                && !AgreesUpToProof(argument, slot)
                && !OwesProof(argument, slot, target.Definition, i))
            {
                return false;
            }
        }

        return true;
    }

    public static bool OwesProof(IMistType argument, IMistType slot, IMistType definition, int ordinal)
    {
        if(definition is not IHasTypeParameters declared
            || !declared.TypeParametersList.Exists(parameter => parameter.Ordinal == ordinal && parameter is { IsDependent: true, IsPack: false })
            || (argument is LiftedType && slot is LiftedType))
        {
            return false;
        }

        if(argument is UnknownType or (UnknownValueType and not RefinementArgument))
        {
            return definition is ClassType or StructType or AbstractType && IsNamedValue(slot);
        }

        return IsRuntimeValue(argument) || IsRuntimeValue(slot);
    }

    private static bool IsRuntimeValue(IMistType value)
    {
        return value is CapturedValue or ParameterValue or RefinementArgument or TypeParameter { IsDependent: true, IsPack: false };
    }

    private static bool IsNamedValue(IMistType value)
    {
        return value is LiftedType { Value: not TypePackValue } || IsRuntimeValue(value);
    }

    private static bool ErasesDependentValue(IMistType argument, IMistType slot, IMistType definition, int ordinal)
    {
        if(argument is not (LiftedType or UnknownValueType or CapturedValue or ParameterValue))
        {
            return false;
        }

        if(slot is UnknownValueType unknown and not RefinementArgument)
        {
            return Same(Normalize(argument), unknown.Domain);
        }

        if(slot is not UnknownType || definition is not IHasTypeParameters declared)
        {
            return false;
        }

        var domain = declared.TypeParametersList
            .FirstOrDefault(parameter => parameter.Ordinal == ordinal && parameter.IsDependent)?.Domain;

        return domain is not null
            && Same(Normalize(argument), Normalize(ConversionRelation.Unrefined(domain)));
    }

    private static bool CrossesDelegateShape(IMistType from, IMistType to)
    {
        return (from is IFunctionType) != (to is IFunctionType)
            && !DelegateShape.UsesReferences(from) && !DelegateShape.UsesReferences(to)
            && to is not IFunctionType { IsPure: true }
            && DelegateShape.Of(from) is { } source
            && DelegateShape.Of(to) is { } target
            && DelegateShape.SameShape(source, target);
    }

    private static bool ExplicitByDeclaration(IMistType from, IMistType to)
    {
        return to switch
        {
            _ when EnumClosings.Underlying(to) is { } underlying
                && Classify(from, underlying) is ConversionKind.Identity or ConversionKind.Implicit => true,
            Newtype { SourceType: { } source } when Reaches(from, source, []) => true,
            RefinedType refined when Reaches(from, refined.BaseType, []) => true,
            _ => from is Newtype { SourceType: { } wrapped } && Reaches(wrapped, to, []),
        };
    }
}