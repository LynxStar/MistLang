using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum StoredRead
{
    CopyOrAlias,
    Move,
    Lease,
}

/// <summary>
/// The ownership-v3 glossary's Owned_Type, Copyable_Value and Owned_Value. Owned_Type reads only what each type's own
/// declaration settled, so no judgment is recomputed from an owner (ownership-v3 Requirement 4.1). It leaves out a
/// Lendable_Composite, which only <see cref="TakesTier"/> counts: every other reader asks about a name that writes no
/// Tier, and Requirement 4.4 judges such a name as an Ordinary_Type. Copyable reads the field-aware
/// <see cref="CloneDerivation"/>, not <c>Origins.IsUnchangeable</c>, whose struct arm counts every value type but a view
/// and stays purity's, and it walks fields for drops, since a field whose type drops gives its holder a synthesized
/// <c>Drop()</c> (drop-semantics Requirement 1).
/// </summary>
internal static class OwnedTypes
{
    public static SubstructuralDiscipline Substructural(IMistType type)
    {
        return ResultTransfers.Discipline(type);
    }

    public static bool IsValue(IMistType type)
    {
        return type is StructType or ConstructedType { Definition: StructType };
    }

    internal static bool IsReferenceStorage(IMistType type)
    {
        return DefinitionOf(Unwrapped(type)) switch
        {
            ClassType => true,
            TypeParameter parameter => parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Class }),
            _ => false,
        };
    }

    public static bool IsValueHolder(IMistType type)
    {
        return IsValue(Requirement.Unrefined(type)) || Unwrapped(type) is ITupleType;
    }

    public static bool IsStructStorage(IMistType type)
    {
        return IsValueHolder(type)
            || (Requirement.Unrefined(type) is TypeParameter parameter
                && parameter.ConstraintsList.Exists(constraint => constraint.Kind is TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable));
    }

    public static bool IsOwnedType(IMistType type, CloneDerivation clones)
    {
        return Unwrapped(type) switch
        {
            UnionType union => union.Constituents.Any(constituent => IsOwnedValue(constituent, clones)),
            ITupleType tuple => tuple.ElementTypes.Any(element => IsOwnedValue(element, clones)),
            TypeParameter parameter => ConstrainedOwned(parameter),
            var array when Indexability.ArrayElement(array) is { } element => BorrowedElements.Lease(element) is not null || IsOwnedValue(element, clones),
            var unwrapped => OwnedDeclarations.IsOwned(unwrapped),
        };
    }

    internal static StoredRead ReadOf(IMistType element, CloneDerivation clones)
    {
        return Unwrapped(element) switch
        {
            IQualifiedType { Ownership: OwnershipKind.Owned } owner => ReadOf(owner.ReferentType, clones),
            IQualifiedType => StoredRead.Lease,
            TypeParameter { ProjectedOwnership: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef } => StoredRead.Lease,
            UnionType union => combine(union.Constituents),
            ITupleType tuple => combine(tuple.ElementTypes),
            var value => IsOwnedValue(value, clones) ? StoredRead.Move : StoredRead.CopyOrAlias,
        };

        StoredRead combine(IReadOnlyList<IMistType> parts)
        {
            var read = StoredRead.CopyOrAlias;
            foreach(var part in parts)
            {
                switch(ReadOf(part, clones))
                {
                    case StoredRead.Lease:
                        return StoredRead.Lease;
                    case StoredRead.Move:
                        read = StoredRead.Move;
                        break;
                }
            }

            return read;
        }
    }

    internal static StoredRead ArrayRead(IMistType type, CloneDerivation clones)
    {
        return Indexability.ArrayElement(Unwrapped(type)) is { } element ? ReadOf(element, clones) : StoredRead.CopyOrAlias;
    }

    public static IMistType? OwnedArrayElement(IMistType type, CloneDerivation clones)
    {
        return Indexability.ArrayElement(Unwrapped(type)) is { } element && IsOwnedValue(element, clones) ? element : null;
    }

    public static IMistType? DroppableArrayElement(IMistType type, CloneDerivation clones)
    {
        return Indexability.ArrayElement(Unwrapped(type)) is { } element
            && (IsOwnedValue(element, clones) || DisciplineOf(element) == SubstructuralDiscipline.Relevant) ? element : null;
    }

    public static bool IsCopyable(IMistType type, CloneDerivation clones)
    {
        return clones.Judge(type).Kind == CloneKind.Unchangeable && !Restricted(clones, type);
    }

    public static bool IsOwnedValue(IMistType type, CloneDerivation clones)
    {
        return IsOwnedType(type, clones) && !IsCopyable(type, clones);
    }

    public static bool TakesTier(IMistType type, CloneDerivation clones)
    {
        return IsOwnedType(type, clones) || IsLendableComposite(type, clones);
    }

    public static bool IsLendableComposite(IMistType type, CloneDerivation clones)
    {
        return Unwrapped(type) switch
        {
            UnionType union => LendingConvention.Located(union) && !union.Constituents.Any(constituent => IsOwnedValue(constituent, clones)),
            ITupleType tuple => LendingConvention.Located(tuple) && !tuple.ElementTypes.Any(element => IsOwnedValue(element, clones)),
            _ => false,
        };
    }

    private static bool Restricted(CloneDerivation clones, IMistType type)
    {
        return Restricted(clones, type, [], new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));
    }

    // A type already seen is told by its structure, because closing a field's type builds a new type each time. A
    // definition met again inside its own expansion answers by its arguments, or a field that closes it over an ever
    // larger argument would never repeat a type; met beside its first closing, not inside it, it is expanded afresh.
    private static bool Restricted(CloneDerivation clones, IMistType type, List<IMistType> seen, HashSet<ConcreteType> open)
    {
        type = Unwrapped(type);

        if(seen.Exists(known => ContextKeys.Same(known, type)))
        {
            return false;
        }

        seen.Add(type);

        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(payload => Restricted(clones, payload, seen, open));
        }

        return type switch
        {
            UnionType union => union.Constituents.Any(constituent => Restricted(clones, constituent, seen, open)),
            ITupleType tuple => tuple.ElementTypes.Any(element => Restricted(clones, element, seen, open)),
            TypeParameter parameter => ConstrainedOwned(parameter),
            _ => Declarations(type).Any(declaration => Substructural(declaration) || DeclaresDrop(declaration))
                || ReleaseCalls.Drops(clones, type, awaitable: false).Any() || HoldsDroppable(clones, type, seen, open),
        };
    }

    private static bool HoldsDroppable(CloneDerivation clones, IMistType type, List<IMistType> seen, HashSet<ConcreteType> open)
    {
        if(DefinitionOf(type) is not ConcreteType definition)
        {
            return false;
        }

        if(!open.Add(definition))
        {
            return Closing(type as ConstructedType).Any(argument => Restricted(clones, argument, seen, open));
        }

        try
        {
            return Declarations(type).Any(declaration => declaration.FieldsList.Exists(field => !field.Modifiers.IsStatic
                && Restricted(clones, type is not ConstructedType closing ? field.Type : TypeSubstitution.ForReceiver(closing).Apply(field.Type, interner: null), seen, open)));
        }
        finally
        {
            _ = open.Remove(definition);
        }
    }

    private static IEnumerable<IMistType> Closing(ConstructedType? closed)
    {
        return closed is null ? [] : [.. closed.TypeArguments, .. Closing(closed.Enclosing)];
    }

    private static bool Substructural(ConcreteType declaration)
    {
        return declaration.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool DeclaresDrop(ConcreteType declaration)
    {
        return declaration.HasDrop || DeclaredDrop(declaration) is not null;
    }

    internal static Method? DeclaredDrop(ConcreteType declaration)
    {
        return declaration.MethodsList.Find(IsDrop);
    }

    internal static bool MayRetain(IMistType type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        return visit(type);

        bool visit(IMistType candidate)
        {
            candidate = Unwrapped(candidate);
            return candidate switch
            {
                IQualifiedType => true,
                UnionType union => union.Constituents.Any(visit),
                ITupleType tuple => tuple.ElementTypes.Any(visit),
                TypeParameter parameter => ConstrainedOwned(parameter),
                _ when Indexability.ArrayElement(candidate) is { } element => visit(element),
                _ => Closing(candidate as ConstructedType).Any(visit)
                    || Declarations(candidate).Any(declaration => visited.Add(declaration)
                        && (declaration is ClassType { ProjectionMode: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef }
                            || declaration.FieldsList.Exists(field => OwnedDeclarations.Holds(field) && visit(field.Type)))),
            };
        }
    }

    internal static IEnumerable<Field> RetainedBackingFields(IMistType type, CloneDerivation clones)
    {
        var declarations = Declarations(type);
        if(DefinitionOf(type) is ConcreteType concrete)
        {
            declarations = declarations.Concat(clones.SubclassesOf(concrete));
        }

        var possible = declarations.ToList();
        return possible.Exists(declaration => declaration.MethodsList.Exists(method => method.ParametersList.Exists(parameter => parameter.IsRetainedByReceiver))
            || declaration.ConstructorsList.Exists(constructor => constructor.ParametersList.Exists(parameter => parameter.IsRetainedByReceiver)))
            ? possible.SelectMany(declaration => declaration.FieldsList).Where(field => OwnedDeclarations.Holds(field)
                && (BorrowedElements.RetainedBacking(field) || BorrowedElements.Lease(field.Type) is not null))
            : [];
    }

    internal static bool IsDrop(Method method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false };
    }

    internal static bool ConstrainedOwned(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine,
        });
    }

    internal static bool CanBeLinear(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine,
        });
    }

    public static IMistType? ClassBound(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
            .FirstOrDefault(bound => (bound is ConstructedType constructed ? constructed.Definition : bound) is ClassType { DerivedClone: not null });
    }

    internal static IEnumerable<ConcreteType> Declarations(IMistType type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = DefinitionOf(type) as ConcreteType; current is not null && visited.Add(current); current = DefinitionOf(current.BaseType) as ConcreteType)
        {
            yield return current;
        }
    }

    private static IMistType? DefinitionOf(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    internal static IMistType Unwrapped(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            ConstructedType { Definition: TypeAlias { AliasedType: { } aliased } } alias
                => Unwrapped(TypeSubstitution.ForReceiver(alias).Apply(aliased, interner: null)),
            RefinedType refined => Unwrapped(refined.BaseType),
            LiftedType lifted => Unwrapped(lifted.Type),
            Newtype { SourceType: { } source } => Unwrapped(source),
            ConstructedType { Definition: Newtype { SourceType: { } source } } newtype
                => Unwrapped(TypeSubstitution.ForReceiver(newtype).Apply(source, interner: null)),
            _ => type,
        };
    }

    internal static TypeParameter? ProjectionOrigin(IMistType type)
    {
        while(ClassType.DisciplineArgument(type) is { } argument)
        {
            type = Unwrapped(argument);
            if(type is TypeParameter parameter)
            {
                return parameter;
            }
        }

        return null;
    }

    public static bool CanCarryLinear(IMistType type)
    {
        return Unwrapped(type) switch
        {
            TypeParameter parameter => CanBeLinear(parameter),
            UnionType union => union.Constituents.Any(CanCarryLinear),
            var array when Indexability.ArrayElement(array) is { } element => CanCarryLinear(element),
            _ => DisciplineOf(type, admitLinearArgument: true) == SubstructuralDiscipline.Linear,
        };
    }

    public static SubstructuralDiscipline DisciplineOf(IMistType type)
    {
        return DisciplineOf(type, admitLinearArgument: false);
    }

    internal static SubstructuralDiscipline DisciplineOf(IMistType type, bool admitLinearArgument, TypeParameter? atDeclaredBound = null)
    {
        var unwrapped = Unwrapped(type);
        return unwrapped switch
        {
            IQualifiedType { Ownership: OwnershipKind.Owned } owned => DisciplineOf(owned.ReferentType, admitLinearArgument, atDeclaredBound),
            IQualifiedType => SubstructuralDiscipline.None,
            TypeParameter parameter => ParameterDiscipline(parameter, admitLinearArgument && !ReferenceEquals(parameter, atDeclaredBound)),
            _ when ClassType.DisciplineArgument(unwrapped) is { } argument => DisciplineOf(argument, admitLinearArgument, atDeclaredBound),
            SpreadType spread => DisciplineOf(spread.Operand, admitLinearArgument, atDeclaredBound),
            UnionType union => strictest(union.Constituents),
            ITupleType tuple => strictest(tuple.ElementTypes),
            _ when Indexability.ArrayElement(unwrapped) is { } element => DisciplineOf(element, admitLinearArgument, atDeclaredBound),
            _ when ResultTransfers.Payloads(unwrapped) is { Count: > 0 } payloads => strictest(payloads),
            _ => UnionMembers.Strictest([Substructural(unwrapped), .. Declarations(unwrapped).Select(declaration => declaration.Discipline)]),
        };

        SubstructuralDiscipline strictest(IReadOnlyList<IMistType> members)
        {
            return UnionMembers.Strictest(members.Select(member => DisciplineOf(member, admitLinearArgument, atDeclaredBound)));
        }
    }

    private static SubstructuralDiscipline ParameterDiscipline(TypeParameter parameter, bool admitLinearArgument)
    {
        var declared = DeclaredDiscipline(parameter) ?? SubstructuralDiscipline.None;
        if(admitLinearArgument && parameter.ProjectedOwnership != OwnershipKind.Unrestricted && AdmitsDiscipline(declared, SubstructuralDiscipline.Linear))
        {
            return SubstructuralDiscipline.Linear;
        }

        return declared;
    }

    internal static SubstructuralDiscipline? DeclaredDiscipline(TypeParameter parameter)
    {
        SubstructuralDiscipline? declared = null;
        foreach(var constraint in parameter.ConstraintsList.OfType<KeywordConstraint>())
        {
            switch(constraint.Kind)
            {
                case TypeParameterConstraintKind.Linear:
                    return SubstructuralDiscipline.Linear;
                case TypeParameterConstraintKind.Affine:
                    declared = SubstructuralDiscipline.Affine;
                    break;
                case TypeParameterConstraintKind.Relevant:
                    declared = SubstructuralDiscipline.Relevant;
                    break;
                case TypeParameterConstraintKind.Owned:
                    declared ??= SubstructuralDiscipline.None;
                    break;
            }
        }

        return declared;
    }

    internal static bool AdmitsDiscipline(SubstructuralDiscipline bound, SubstructuralDiscipline argument)
    {
        return argument == bound || (argument == SubstructuralDiscipline.Linear && bound is SubstructuralDiscipline.Affine or SubstructuralDiscipline.Relevant);
    }

    public static bool UndroppedTuple(IMistType type, bool admitLinearArgument = false, TypeParameter? atDeclaredBound = null)
    {
        return Unwrapped(type) switch
        {
            UnionType union => union.Constituents.Any(member => UndroppedTuple(member, admitLinearArgument, atDeclaredBound)),
            ITupleType tuple => DisciplineOf(tuple, admitLinearArgument, atDeclaredBound) != SubstructuralDiscipline.None,
            _ => false,
        };
    }

    public static bool Holdable(IMistType type, CloneDerivation clones)
    {
        return Unwrapped(type) switch
        {
            ErrorType or NotProjectedType or UnknownValueType => true,
            SpreadType spread => Holdable(spread.Operand, clones),
            TypeParameter parameter => ConstrainedOwned(parameter) || IsPlaceholder(parameter) || IsProjectedCompanion(parameter),
            var unwrapped when IsOwnedType(unwrapped, clones) || clones.Judge(unwrapped).Kind == CloneKind.Unchangeable => true,
            UnionType union => union.Constituents.All(constituent => Holdable(constituent, clones)),
            ITupleType tuple => tuple.ElementTypes.All(element => Holdable(element, clones)),
            _ => false,
        };
    }

    // The projection's storage rule binds a companion slot at each closing, so the declaration may hold it.
    public static bool IsProjectedCompanion(TypeParameter parameter)
    {
        return parameter is { DeclaringMethod: null, ProjectedOwnership: null, DeclaringType: ClassType { DisciplineSlot: not null } };
    }

    public static bool IsPlaceholder(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is null && parameter.DeclaringType is TypeAlias or Newtype;
    }
}