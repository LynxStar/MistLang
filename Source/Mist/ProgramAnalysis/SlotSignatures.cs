using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Abstract-type-unification Requirements 14.5/28.4 and ref-parameters Requirement 7.5 require
/// exact passing and types after pack expansion, inheritance substitution and method-parameter
/// renaming by <see cref="Closing"/>. Unclosed abstract parameters and associated slots agree
/// with anything because missing arguments/fillers belong to <see cref="ConformanceAnalyzer"/>;
/// errors also suppress disagreement. <see cref="Strengthened"/> judges constraints separately.
/// Refinements are transparent at the top and in constructed arguments; the refinement rule
/// judges stronger restrictions. Tuple and function components remain nominal outside CLR dispatch and union
/// constituents everywhere, except that tuple element names never count (assembly-type-provider 7.7). Owned
/// returns are judged separately, by <see cref="ReturnsOwned"/>.
/// </summary>
internal static class SlotSignatures
{
    private enum TypeComparison
    {
        Structural,
        Nominal,
        ClrDispatch,
    }

    public static bool Agree(IMistType slot, IMistType filler)
    {
        return Agree(slot, filler, TypeComparison.Structural);
    }

    public static bool AgreeForClrDispatch(IMistType slot, IMistType filler)
    {
        return Agree(slot, filler, TypeComparison.ClrDispatch);
    }

    public static bool Answers(CloneDerivation clones, Method slot, Method filler, TypeSubstitution substitution, TypeInterner interner)
    {
        return Answers(clones, slot, filler, substitution, TypeSubstitution.Empty, interner);
    }

    public static bool Answers(CloneDerivation clones,
        Method slot, Method filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, TypeInterner? interner)
    {
        return Answers(clones, slot, filler, slotSubstitution, fillerSubstitution, interner, TypeComparison.Structural);
    }

    public static bool AnswersForClrDispatch(CloneDerivation clones,
        Method slot, Method filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, TypeInterner interner)
    {
        return Answers(clones, slot, filler, slotSubstitution, fillerSubstitution, interner, TypeComparison.ClrDispatch);
    }

    private static bool Answers(CloneDerivation clones,
        Method slot, Method filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, TypeInterner? interner,
        TypeComparison comparison)
    {
        if(slot.TypeParametersList.Count != filler.TypeParametersList.Count || !SameReturnPassing(slot.Modifiers, filler.Modifiers)
            || !AdmitsSlotConditions(clones, slot, filler, slotSubstitution, fillerSubstitution, interner)
            || filler.ReturnedLoanParameter != slot.ReturnedLoanParameter
            || filler.EmptyStorageConditions.Except(slot.EmptyStorageConditions).Any())
        {
            return false;
        }

        var closing = Closing(slot, filler, slotSubstitution);

        return Agree(closing.Apply(slot.ReturnType, interner), fillerSubstitution.Apply(filler.ReturnType, interner), comparison)
            && ParametersAgree(
                ValuePack.Expand(slot.ParametersList, closing, interner), TypeSubstitution.Empty, filler.ParametersList, fillerSubstitution, interner, comparison);
    }

    private static bool AdmitsSlotConditions(CloneDerivation clones, Method slot, Method filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, TypeInterner? interner)
    {
        if(filler.EnclosingConditions.Count == 0)
        {
            return true;
        }

        var types = interner ?? new();
        var evidence = fillerSubstitution;
        foreach(var condition in slot.EnclosingConditions)
        {
            if(slotSubstitution.Apply(condition.EnclosingParameter!, types) is TypeParameter offered)
            {
                evidence = evidence.With(offered, condition);
            }
        }

        // A slot of an abstract the class conforms to only where it can copy its element asks for nothing the conformance has not proven.
        var proven = slot.DeclaringType is AbstractType { TypeParametersList: var closed } && filler.DeclaringType is ClassType { CopiedSlot: { } copied }
            && closed.Exists(parameter => TypeParameterOccurrences.Mentions(slotSubstitution.Apply(parameter, types), copied)) ? copied : null;
        return filler.EnclosingConditions.All(condition => ReferenceEquals(condition, proven) || OverloadResolution.AdmitsCondition(condition, evidence, types, clones: clones));
    }

    public static bool Answers(
        Indexer slot, Indexer filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, TypeInterner? interner)
    {
        return SameReturnPassing(slot.Modifiers, filler.Modifiers)
            && Agree(slotSubstitution.Apply(slot.Type, interner), fillerSubstitution.Apply(filler.Type, interner))
            && ParametersAgree(slot.ParametersList, slotSubstitution, filler.ParametersList, fillerSubstitution, interner, TypeComparison.Structural);
    }

    public static TypeSubstitution Closing(Method slot, Method filler, TypeSubstitution substitution)
    {
        return substitution.Extend(TypeSubstitution.ForParameters(slot.TypeParametersList, [.. filler.TypeParametersList]));
    }

    public static IEnumerable<(TypeParameter Parameter, TypeParameterConstraint Constraint)> Strengthened(
        Method slot, Method filler, TypeSubstitution slotSubstitution, TypeSubstitution fillerSubstitution, SyntaxNode at, TypeInterner interner)
    {
        var closing = Closing(slot, filler, slotSubstitution);

        for(var i = 0; i < slot.TypeParametersList.Count && i < filler.TypeParametersList.Count; i++)
        {
            var answering = filler.TypeParametersList[i];
            var promised = slot.TypeParametersList[i].ConstraintsList.Select(constraint => ConstraintAnalyzer.Closed(constraint, closing, interner)).ToList();

            if(promised.Contains(null))
            {
                continue;
            }

            var offered = new TypeParameter(answering.Name, answering.Ordinal, answering.Scope, answering.DeclaringType)
            {
                IsDependent = answering.IsDependent,
                Domain = answering.Domain,
            };
            offered.ConstraintsList.AddRange(promised!);

            foreach(var required in answering.ConstraintsList)
            {
                if(ConstraintEntailment.Decide(new TypeArgumentClosing(answering, offered, at, fillerSubstitution), required, interner) is not null)
                {
                    yield return (answering, required);
                }
            }
        }
    }

    public static IEnumerable<ConformanceAnalyzer.Filler> ExactFirst(
        IEnumerable<ConformanceAnalyzer.Filler> fillers, Method slot, TypeSubstitution substitution, TypeInterner? interner)
    {
        var parameters = ValuePack.Expand(slot.ParametersList, substitution, interner);

        return fillers.OrderBy(filler => filler.Method is { } method && method.ParametersList.Count == parameters.Count
            && parameters.Zip(method.ParametersList).All(pair =>
                !IsIndeterminate(Structural(filler.Substitution.Apply(pair.Second.Type, interner)))
                || IsIndeterminate(Structural(pair.First.Type)))
            ? 0
            : 1);
    }

    public static bool ReturnsOwned(Method method)
    {
        return method.Modifiers.IsOwned || method.ReturnOwnership == OwnershipKind.Owned;
    }

    public static bool OwesOwnedReturn(Method slot, TypeSubstitution substitution, TypeInterner interner, CloneDerivation clones)
    {
        return ReturnsOwned(slot) || (CloneCalls.IsSlot(slot) && OwnedTypes.IsOwnedValue(substitution.Apply(slot.ReturnType, interner), clones));
    }

    public static string Display(Method slot, TypeSubstitution substitution, TypeInterner interner, bool owed = false)
    {
        var parameters = string.Join(", ", ValuePack.Expand(slot.ParametersList, substitution, interner).Select(
            parameter => Display(parameter.Modifier.Direction, parameter.Type)));
        var owned = owed || ReturnsOwned(slot) ? "owned " : "";
        var generic = slot.TypeParametersList.Count > 0 ? $"<{string.Join(", ", slot.TypeParametersList.Select(parameter => parameter.Name))}>" : "";

        return $"{owned}{Returned(slot.Modifiers)}{TypeDisplay.Mist(substitution.Apply(slot.ReturnType, interner))} {slot.Name}{generic}({parameters})";
    }

    public static string Display(Indexer slot, TypeSubstitution substitution, TypeInterner interner)
    {
        return $"{Returned(slot.Modifiers)}{TypeDisplay.Mist(substitution.Apply(slot.Type, interner))} {Name(slot, substitution, interner)}";
    }

    public static string Name(Indexer slot, TypeSubstitution substitution, TypeInterner interner)
    {
        var parameters = string.Join(", ", slot.ParametersList.Select(
            parameter => Display(parameter.Modifier.Direction, substitution.Apply(parameter.Type, interner))));

        return $"this[{parameters}]";
    }

    private static bool Agree(IMistType slot, IMistType filler, TypeComparison comparison)
    {
        if(comparison == TypeComparison.Nominal && (slot, filler) is not (ITupleType, ITupleType) && (IsNamed(slot) || IsNamed(filler)))
        {
            return slot.FullyQualifiedName == filler.FullyQualifiedName;
        }

        if(comparison == TypeComparison.ClrDispatch)
        {
            slot = WithoutClrReferenceOptional(slot);
            filler = WithoutClrReferenceOptional(filler);
            if(slot is FunctionType { ClrDelegateType: { } slotDelegate })
            {
                return !IsIndeterminate(slotDelegate) && Agree(slotDelegate, filler, comparison);
            }

            if(filler is FunctionType { ClrDelegateType: { } fillerDelegate })
            {
                return !IsIndeterminate(fillerDelegate) && Agree(slot, fillerDelegate, comparison);
            }
        }

        slot = Structural(slot);
        filler = Structural(filler);

        if(slot is AssociatedType && filler is AssociatedType)
        {
            return ConversionRelation.IsIdentity(slot, filler);
        }

        if(ReferenceEquals(slot, filler) || IsIndeterminate(slot) || IsIndeterminate(filler))
        {
            return true;
        }

        if(comparison == TypeComparison.ClrDispatch
            && ClrOptionalPayload(slot) is { } slotPayload && ClrOptionalPayload(filler) is { } fillerPayload)
        {
            return Agree(slotPayload, fillerPayload, comparison);
        }

        var componentComparison = comparison == TypeComparison.ClrDispatch ? comparison : TypeComparison.Nominal;
        return (slot, filler) switch
        {
            (PackElementType left, PackElementType right) => ReferenceEquals(left.Pack, right.Pack) && left.Index == right.Index,
            (TypeParameter, _) or (_, TypeParameter) => false,
            (ConstructedType left, ConstructedType right) => AgreeConstructed(left, right, comparison),
            (TupleType left, TupleType right) => AgreeEach(left.ElementTypes, right.ElementTypes, componentComparison),
            (TupleType left, _) when comparison == TypeComparison.ClrDispatch => AgreeClrTuple(left.ElementTypes, filler),
            (_, TupleType right) when comparison == TypeComparison.ClrDispatch => AgreeClrTuple(right.ElementTypes, slot),
            // Wider unions use distinct CLR carriers even when their constituents have equivalent CLR signatures.
            (UnionType left, UnionType right) => left.Constituents.Count == right.Constituents.Count
                && left.Constituents.All(constituent => right.Constituents.Any(other => Agree(constituent, other, TypeComparison.Nominal))),
            (FunctionType left, FunctionType right) => (comparison == TypeComparison.ClrDispatch || left.IsPure == right.IsPure)
                && Agree(left.ReturnType, right.ReturnType, componentComparison)
                && AgreeEach(left.ParameterTypes, right.ParameterTypes, componentComparison),
            (SpreadType left, SpreadType right) => Agree(left.Operand, right.Operand, comparison),
            (LiftedType { Value: TypePackValue left }, LiftedType { Value: TypePackValue right }) => AgreeEach(left.Elements, right.Elements, comparison),
            (ConstructedType or TupleType or UnionType or FunctionType or SpreadType, _) => false,
            (_, ConstructedType or TupleType or UnionType or FunctionType or SpreadType) => false,
            _ => slot.FullyQualifiedName == filler.FullyQualifiedName,
        };
    }

    private static bool AgreeClrTuple(IReadOnlyList<IMistType> elements, IMistType type, int offset = 0)
    {
        const int restPosition = 7;
        var remaining = elements.Count - offset;
        type = Structural(type);
        if(type is TupleType tuple)
        {
            return remaining == tuple.ElementTypes.Count
                && elements.Skip(offset).Zip(tuple.ElementTypes).All(pair => AgreeForClrDispatch(pair.First, pair.Second));
        }

        if(remaining == 0)
        {
            return type is StructType { Assembly.Kind: MistAssemblyKind.Ambient, ClrMetadataName: "System.ValueTuple" };
        }

        var arity = Math.Min(remaining, restPosition + 1);
        if(type is not ConstructedType { Definition: StructType { Assembly.Kind: MistAssemblyKind.Ambient } definition } constructed
            || definition.ClrMetadataName != $"System.ValueTuple`{arity}" || constructed.TypeArguments.Count != arity)
        {
            return false;
        }

        var arguments = constructed.TypeArguments;
        return elements.Skip(offset).Take(restPosition).Zip(arguments).All(pair => AgreeForClrDispatch(pair.First, pair.Second))
            && (remaining <= restPosition || AgreeClrTuple(elements, arguments[restPosition], offset + restPosition));
    }

    private static bool AgreeConstructed(ConstructedType slot, ConstructedType filler, TypeComparison comparison)
    {
        if(!Agree(slot.Definition, filler.Definition, comparison) || !AgreeEnclosing(slot.Enclosing, filler.Enclosing, comparison))
        {
            return false;
        }

        if(comparison == TypeComparison.ClrDispatch && WellKnownTypes.HasErasedLength(slot.Definition))
        {
            return slot.ClrNonVectorArrayRank == filler.ClrNonVectorArrayRank
                && slot.TypeArguments.Count > 0 && filler.TypeArguments.Count > 0
                && Agree(slot.TypeArguments[0], filler.TypeArguments[0], comparison);
        }

        return AgreeEach(slot.TypeArguments, filler.TypeArguments, comparison);
    }

    private static IMistType WithoutClrReferenceOptional(IMistType type)
    {
        type = Requirement.Unrefined(type);
        return OptionalUnion.InnerType(type) is { } inner && IsClrReferenceOptionalPayload(inner)
            ? Requirement.Unrefined(inner)
            : type;
    }

    private static bool IsClrReferenceOptionalPayload(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            ClassType or AbstractType or FunctionType or UnknownType => true,
            ConstructedType constructed => IsClrReferenceOptionalPayload(constructed.Definition),
            TypeParameter parameter => !parameter.ConstraintsList.Exists(
                constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable }),
            _ => false,
        };
    }

    private static IMistType? ClrOptionalPayload(IMistType type)
    {
        return type is ConstructedType
        {
            Definition: StructType { Assembly.Kind: MistAssemblyKind.Ambient, ClrMetadataName: "System.Nullable`1" },
            TypeArguments: [var payload],
        } ? payload : OptionalUnion.InnerType(type);
    }

    private static bool ParametersAgree(
        IReadOnlyList<Parameter> slot, TypeSubstitution slotSubstitution, IReadOnlyList<Parameter> filler, TypeSubstitution fillerSubstitution,
        TypeInterner? interner, TypeComparison comparison)
    {
        if(slot.Count != filler.Count)
        {
            return false;
        }

        for(var i = 0; i < slot.Count; i++)
        {
            if(!LeaseAgrees(slot[i], filler[i])
                || slot[i].Modifier.Direction != filler[i].Modifier.Direction
                || !Agree(slotSubstitution.Apply(slot[i].Type, interner), fillerSubstitution.Apply(filler[i].Type, interner), comparison))
            {
                return false;
            }
        }

        return true;
    }

    private static bool LeaseAgrees(Parameter slot, Parameter filler)
    {
        if(filler.IsRetainedByReceiver && filler.RetainedOwnership != slot.RetainedOwnership)
        {
            return false;
        }

        return Levels.OfArgument(slot.Modifier) is not { } offered || OwnershipTable.Granted(offered) is not { } holder
            || (Levels.OfArgument(filler.Modifier) is { } required && OwnershipTable.HolderAllows(holder, required, 0));
    }

    internal static bool SameReturnPassing(MemberModifiers slot, MemberModifiers filler)
    {
        return slot.IsRef == filler.IsRef && slot.ReturnsReadonlyRef == filler.ReturnsReadonlyRef;
    }

    private static bool AgreeEach(IReadOnlyList<IMistType> slot, IReadOnlyList<IMistType> filler, TypeComparison comparison)
    {
        return slot.Count == filler.Count && slot.Zip(filler).All(pair => Agree(pair.First, pair.Second, comparison));
    }

    private static bool AgreeEnclosing(ConstructedType? slot, ConstructedType? filler, TypeComparison comparison)
    {
        return slot is null || filler is null ? slot is null && filler is null : Agree(slot, filler, comparison);
    }

    private static string Display(ByRefDirection direction, IMistType type)
    {
        var passing = direction switch
        {
            ByRefDirection.Ref => "ref ",
            ByRefDirection.In => "readonly ref ",
            ByRefDirection.Out => "out ",
            _ => "",
        };

        return $"{passing}{TypeDisplay.Mist(type)}";
    }

    private static string Returned(MemberModifiers modifiers)
    {
        return !modifiers.IsRef ? "" : modifiers.ReturnsReadonlyRef ? "readonly ref " : "ref ";
    }

    private static bool IsIndeterminate(IMistType type)
    {
        return type switch
        {
            ErrorType or NotProjectedType => true,
            PackElementType element => IsIndeterminate(element.Pack),
            TypeParameter parameter => parameter.DeclaringType is AbstractType,
            ConstructedType { Definition: TypeParameter definition } => IsIndeterminate(definition),
            _ => false,
        };
    }

    private static bool IsNamed(IMistType type)
    {
        return type is INamedTupleType or RefinedType or TypeAlias;
    }

    private static IMistType Structural(IMistType type)
    {
        return type switch
        {
            TypeParameter { EnclosingParameter: { } origin } => origin,
            INamedTupleType named => named.Underlying,
            RefinedType refined => Structural(refined.BaseType),
            TypeAlias { AliasedType: RefinedType refined } => Structural(refined),
            _ => type,
        };
    }
}