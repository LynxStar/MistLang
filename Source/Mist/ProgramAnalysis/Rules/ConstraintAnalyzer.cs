using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Mist-only constraints erase, so generated C# cannot enforce them. Open arguments are judged by
/// <see cref="ConstraintEntailment"/> against their declarations; a forwarded pack's constraints promise
/// the requirement for every element, whether forwarded whole, spread or projected.
/// </summary>
internal sealed class ConstraintAnalyzer : IProgramAnalyzer
{
    public string Id => "declaration-shape-checks";

    public void Analyze(AnalysisContext context)
    {
        var closures = context.Model.ConstructorConstraintClosures;

        foreach(var closing in closures.Closings.Concat(closures.OpenClosings))
        {
            if(closing.Argument is ErrorType || !context.IsInSource(closing.Node))
            {
                continue;
            }

            if(!FillsDeclaredLength(closing.Parameter, closing.Argument))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ConstraintNotSatisfied, closing.Node, [],
                    DiagnosticSnapshot.Type(closing.Argument), new OptionalValue(SlotKind.Type, null),
                    new OptionalValue(SlotKind.Name, new NameValue($"Type[{closing.Parameter.PackLength}]")), new NameValue(closing.Parameter.Name), Because(null));
            }

            if(closing.Parameter.HasInvalidConstraints || closing.Argument is TypeParameter { HasInvalidConstraints: true })
            {
                continue;
            }

            HashSet<IMistType>? refusedProducts = null;

            foreach(var constraint in CheckedConstraints(closing.Parameter))
            {
                foreach(var argument in Arguments(closing, constraint))
                {
                    if(constraint is ConstructorConstraint && RefinementClosings.NoCreationValue(argument) is { } slot)
                    {
                        if((refusedProducts ??= new HashSet<IMistType>(ReferenceEqualityComparer.Instance)).Add(argument))
                        {
                            ReportNoValue(context, closing.Node, argument, slot);
                        }

                        continue;
                    }

                    Judge(context, At(closing, argument), closing.Filling is { } filling
                        ? AppliedSlotConstraints.Closed(constraint, argument, filling.Closing, closing.Closing, filling.Conformer, context.Model.TypeInterner, fillsSlot: false) : constraint);
                }
            }
        }

        foreach(var closing in ClrClassBounds.Refused(closures.Closings, closures.OpenClosings).Where(closing => context.IsInSource(closing.Node)))
        {
            context.Report(
                ProgramAnalysisDiagnostics.ConstraintNotSatisfied, closing.Node, [],
                DiagnosticSnapshot.Type(closing.Argument), new OptionalValue(SlotKind.Type, null),
                new OptionalValue(SlotKind.Name, new NameValue("class")), new NameValue(closing.Parameter.Name),
                Because("it is an enum, which is stored in place, and .NET asks for a reference type"));
        }

        foreach(var node in context.Nodes)
        {
            foreach(var (closing, constraint) in ProjectedReceiverConstraints.Refused(node, context.Model, context.ScopeOf(node))
                .Where(refused => context.IsInSource(refused.Closing.Node)))
            {
                if(constraint is ConstructorConstraint && RefinementClosings.NoCreationValue(closing.Argument) is { } slot)
                {
                    ReportNoValue(context, closing.Node, closing.Argument, slot);
                    continue;
                }

                Judge(context, closing, constraint);
            }
        }

        foreach(var use in context.Model.TypeClosings)
        {
            if(use.Definition is not TypeAlias || !context.IsInSource(use.Node))
            {
                continue;
            }

            foreach(var refusal in ForwardedConstructorRefusals(use, context.Model.TypeInterner, context.Model.Clones))
            {
                ReportConstructor(context, refusal, ProgramAnalysisDiagnostics.ConstructorConstraintNotSatisfied, []);
            }
        }
    }

    internal static IEnumerable<TypeParameterConstraint> CheckedConstraints(TypeParameter parameter)
    {
        // The written new() lets the body bind new T() even when its own value-type bound makes the emitted constraint redundant.
        var valueBound = ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct);
        return parameter.ConstraintsList.Where(constraint => !valueBound || constraint is not ConstructorConstraint { ParameterTypes.Count: 0 });
    }

    internal static IEnumerable<TypeArgumentClosing> ForwardedConstructorRefusals(TypeClosing use, TypeInterner interner, CloneDerivation clones)
    {
        if(use.Definition is not TypeAlias { IsFailed: false, AliasedType: { } target } alias)
        {
            yield break;
        }

        var substitution = TypeSubstitution.ForReceiver(use.Enclosing)
            .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, use.Arguments));
        var admitted = new Dictionary<TypeParameter, IMistType>();
        foreach(var (parameter, argument) in substitution.Bindings)
        {
            if(parameter.HasInvalidConstraints || argument is TypeParameter || Failed(argument)
                || !ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct))
            {
                continue;
            }

            var closing = new TypeArgumentClosing(parameter, argument, use.Node, substitution);
            if(CheckedConstraints(parameter).All(constraint => Decide(closing, constraint, interner, clones) is null))
            {
                admitted.Add(parameter, argument);
            }
        }

        if(admitted.Count == 0)
        {
            yield break;
        }

        var reported = new HashSet<TypeParameter>();
        var constraintToCheck = new ConstructorConstraint([]);
        var targetBindings = TargetConstructions(target, new HashSet<IMistType>(ReferenceEqualityComparer.Instance))
            .Select(TypeSubstitution.ForReceiver);
        foreach(var bindings in AliasTargetBindings(alias, TypeSubstitution.Empty, interner, []).Concat(targetBindings))
        {
            foreach(var (parameter, openArgument) in bindings.Bindings)
            {
                if(openArgument is not TypeParameter forwarded || !admitted.TryGetValue(forwarded, out var argument)
                    || reported.Contains(forwarded) || parameter.HasInvalidConstraints
                    || !CheckedConstraints(parameter).Any(constraint => constraint is ConstructorConstraint { ParameterTypes.Count: 0 }))
                {
                    continue;
                }

                if(!Satisfies(argument, constraintToCheck, interner, clones))
                {
                    _ = reported.Add(forwarded);
                    var closing = bindings.CloseArguments(substitution, interner);
                    yield return new TypeArgumentClosing(parameter, argument, use.Node, closing, use.BoundIn, use.Site, use.Subject);
                }
            }
        }
    }

    private static IEnumerable<TypeSubstitution> AliasTargetBindings(
        TypeAlias alias, TypeSubstitution forwarding, TypeInterner interner, HashSet<TypeAlias> expanding)
    {
        if(!expanding.Add(alias))
        {
            yield break;
        }

        try
        {
            foreach(var application in alias.SubstitutionApplications)
            {
                if(application.Type is not ConstructedType { Definition: TypeAlias { IsFailed: false } nested } construction)
                {
                    continue;
                }

                var bindings = TypeSubstitution.ForReceiver(construction).CloseArguments(forwarding, interner);
                yield return bindings;

                foreach(var deeper in AliasTargetBindings(nested, bindings, interner, expanding))
                {
                    yield return deeper;
                }
            }
        }
        finally
        {
            _ = expanding.Remove(alias);
        }
    }

    private static IEnumerable<ConstructedType> TargetConstructions(IMistType target, HashSet<IMistType> visited)
    {
        if(!visited.Add(target))
        {
            yield break;
        }

        if(target is ConstructedType construction)
        {
            yield return construction;
        }

        foreach(var part in ClosedContainment.Children(target))
        {
            foreach(var nested in TargetConstructions(part, visited))
            {
                yield return nested;
            }
        }
    }

    /// <summary>
    /// Judged at every closing because indexing a pack declared <c>Type[N]</c> in a type position (variadics
    /// Requirement 6.5) is held to the declared N alone, once, where the index is written.
    /// </summary>
    internal static bool FillsDeclaredLength(TypeParameter parameter, IMistType argument)
    {
        if(parameter.PackLength is not { } declared || argument is not LiftedType { Value: TypePackValue pack })
        {
            return true;
        }

        var given = 0;

        foreach(var element in pack.Elements)
        {
            if(element is not SpreadType spread)
            {
                given++;
                continue;
            }

            if(spread.Operand is not TypeParameter { PackLength: { } spliced })
            {
                return false;
            }

            given += spliced;
        }

        return given == declared;
    }

    private static IEnumerable<IMistType> Arguments(TypeArgumentClosing closing, TypeParameterConstraint constraint)
    {
        if(!closing.Parameter.IsPack)
        {
            return [closing.Argument];
        }

        if(constraint.Kind == TypeParameterConstraintKind.Stampable)
        {
            return closing.Argument is LiftedType { Value: TypePackValue pack }
                ? pack.Elements.Select(element => element is SpreadType spread ? spread.Operand : element)
                : [closing.Argument];
        }

        return closing.Argument switch
        {
            LiftedType { Value: TypePackValue otherPack } => otherPack.Elements.SelectMany(element => element switch
            {
                SpreadType { Operand: TupleType tuple } => tuple.ElementTypes,
                SpreadType spread => [spread.Operand],
                _ => [element],
            }),
            TypeParameter whole => [whole],
            _ => [],
        };
    }

    internal static bool Admits(
        TypeArgumentClosing closing, TypeInterner interner, CloneDerivation clones, Func<TypeParameterConstraint, bool>? reads = null)
    {
        return FillsDeclaredLength(closing.Parameter, closing.Argument)
            && CheckedConstraints(closing.Parameter).Where(constraint => reads?.Invoke(constraint) != false).All(constraint => Arguments(closing, constraint)
                .All(argument => DecideArgument(At(closing, argument), constraint, interner, clones) is null));
    }

    private static TypeArgumentClosing At(TypeArgumentClosing closing, IMistType argument)
    {
        return closing with { Argument = argument, Closing = closing.Closing.With(closing.Parameter, argument) };
    }

    internal static MistDiagnostic? DecideArgument(
        TypeArgumentClosing closing, TypeParameterConstraint declared, TypeInterner interner, CloneDerivation clones)
    {
        return closing.Argument is TypeParameter
            ? ConstraintEntailment.Decide(closing, declared, interner, clones)
            : Decide(closing, declared, interner, clones);
    }

    private static void Judge(AnalysisContext context, TypeArgumentClosing closing, TypeParameterConstraint declared)
    {
        if(DecideArgument(closing, declared, context.Model.TypeInterner, context.Model.Clones) is not { } descriptor
            || Closed(declared, closing.Closing, context.Model.TypeInterner) is not { } constraint)
        {
            return;
        }

        var argument = closing.Argument;

        if(constraint is TypeConstraint cloneConstraint && RequiresClone(argument, cloneConstraint.ConstraintType)
            && CloneDerivation.IsInMist((argument is ConstructedType construction ? construction.Definition : argument) as MistType)
            && context.Model.Clones.Judge(argument).Refusal is { } refusal)
        {
            context.Report(ProgramAnalysisDiagnostics.NotClonable, closing.Node, [],
                DiagnosticSnapshot.Type(argument), new NameValue(CloneDerivation.Describe(argument, refusal)));
        }
        else if(constraint is ConstructorConstraint required)
        {
            ReportConstructor(context, closing, descriptor, required.ParameterTypes);
        }
        else
        {
            context.Report(
                descriptor, closing.Node, [],
                DiagnosticSnapshot.Type(argument),
                new OptionalValue(SlotKind.Type, constraint is TypeConstraint typed ? DiagnosticSnapshot.Type(typed.ConstraintType) : null),
                new OptionalValue(SlotKind.Name, constraint is TypeConstraint ? null : new NameValue(constraint.Kind.ToString().ToLowerInvariant())),
                new NameValue(closing.Parameter.Name),
                Because(WhyNot(argument, constraint)));
        }
    }

    internal static string? WhyNot(IMistType argument, TypeParameterConstraint constraint)
    {
        return constraint switch
        {
            { Kind: TypeParameterConstraintKind.Stampable } => Stampability.WhyNotStampable(argument),
            TypeConstraint bound when IsMistEnumBase(WithoutRefinement(argument), bound.ConstraintType)
                => EnumClosings.Declared(WithoutRefinement(argument))!.WhyNotAmbient?.Invoke(),
            _ => null,
        };
    }

    private static OptionalValue Because(string? reason)
    {
        return new OptionalValue(SlotKind.Name, reason is null ? null : new NameValue($" because {reason}"));
    }

    private static void ReportNoValue(AnalysisContext context, SyntaxNode node, IMistType argument, TypeParameter slot)
    {
        context.Report(ProgramModelDiagnostics.ClosingHasNoValue, node, [], DiagnosticSnapshot.Type(argument),
            new NameValue(slot.Name), new OptionalValue(SlotKind.Name, null));
    }

    private static void ReportConstructor(AnalysisContext context, TypeArgumentClosing closing, MistDiagnostic descriptor, IReadOnlyList<IMistType> signature)
    {
        context.Report(descriptor, closing.Node, [], DiagnosticSnapshot.Type(closing.Argument),
            new SequenceValue(SlotKind.Type, [.. signature.Select(DiagnosticSnapshot.Type)]), new NameValue(closing.Parameter.Name));
    }

    internal static MistDiagnostic? Decide(TypeArgumentClosing closing, TypeParameterConstraint declared, TypeInterner interner, CloneDerivation clones)
    {
        if(Failed(closing.Argument)
            || Closed(declared, closing.Closing, interner) is not { } constraint)
        {
            return null;
        }

        if(constraint.Kind == TypeParameterConstraintKind.Class && ReferenceShape(closing.Argument) is TypeParameter parameter)
        {
            return ConstraintEntailment.Decide(closing with { Argument = parameter }, constraint, interner, clones);
        }

        if(constraint is TypeConstraint bound && AbstractCallTypes.DependsOnAbstractParameter(closing.Parameter)
            && Assignability.RequiresUnknownView(closing.Argument, bound.ConstraintType))
        {
            return ProgramAnalysisDiagnostics.ConstraintNotSatisfied;
        }

        if(Satisfies(closing.Argument, constraint, interner, clones) && !BuildsUnknown(closing, constraint))
        {
            return null;
        }

        return constraint is ConstructorConstraint
            ? ProgramAnalysisDiagnostics.ConstructorConstraintNotSatisfied
            : ProgramAnalysisDiagnostics.ConstraintNotSatisfied;
    }

    private static bool BuildsUnknown(TypeArgumentClosing closing, TypeParameterConstraint constraint)
    {
        return constraint is ConstructorConstraint && closing.Parameter.DeclaringMethod is not null && ReferenceShape(closing.Argument) is UnknownType;
    }

    internal static bool Admits(IMistType filler, TypeParameterConstraint declared, TypeSubstitution closing, TypeInterner interner, CloneDerivation clones)
    {
        return Failed(filler) || Closed(declared, closing, interner) is not { } constraint
            || (filler is TypeParameter offered ? ConstraintEntailment.Entails(offered, constraint, interner) : Satisfies(filler, constraint, interner, clones));
    }

    internal static bool Satisfies(IMistType argument, TypeParameterConstraint constraint, TypeInterner? interner, CloneDerivation clones)
    {
        var definition = argument is ConstructedType constructed ? constructed.Definition : argument;

        return constraint switch
        {
            TypeConstraint typed when ClonesByDerivation(argument, typed.ConstraintType) => clones.Judge(argument).Kind != CloneKind.Refused,
            TypeConstraint typed => IsClrEnumBase(argument, typed.ConstraintType) || Is(argument, typed.ConstraintType, interner),
            ConstructorConstraint constructor => HasConstructor(argument, constructor.ParameterTypes, interner),
            KeywordConstraint keyword => Keyword(keyword.Kind, argument, definition, clones),
            _ => true,
        };
    }

    private static bool ClonesByDerivation(IMistType argument, IMistType constraint)
    {
        return RequiresClone(argument, constraint)
            && (argument is ConstructedType constructed ? constructed.Definition : argument) is ConcreteType { DerivedClone: not null };
    }

    private static bool RequiresClone(IMistType argument, IMistType constraint)
    {
        return constraint is ConstructedType { TypeArguments: [var itself] } clonable
            && clonable.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName
            && itself.FullyQualifiedName == argument.FullyQualifiedName;
    }

    /// <summary>
    /// <see cref="EnumType"/> holds no base type, so the one every CLR enum has is answered here. A Mist enum has it
    /// where <see cref="EnumType.WhyNotAmbient"/> gives no reason against it.
    /// </summary>
    private static bool IsClrEnumBase(IMistType argument, IMistType constraint)
    {
        return IsMistEnumBase(argument, constraint)
            ? EnumClosings.Declared(argument) is { WhyNotAmbient: { } judge } && judge() is null
            : argument is EnumType { Assembly.Kind: MistAssemblyKind.Ambient } && constraint.FullyQualifiedName == "System.Enum";
    }

    internal static bool IsMistEnumBase(IMistType argument, IMistType constraint)
    {
        return EnumClosings.Declared(argument) is { Assembly.HasMistSource: true } && constraint.FullyQualifiedName == "System.Enum";
    }

    /// <summary>
    /// A type constraint asks what the argument IS (generic-constraints spec), so an operator conversion
    /// satisfies nothing.
    /// </summary>
    private static bool Is(IMistType argument, IMistType constraint, TypeInterner? interner)
    {
        return ConversionClassifier.ClassifyBuiltInCast(argument, constraint, interner) switch
        {
            ConversionKind.Identity or ConversionKind.Unclassified => true,
            ConversionKind.Implicit => ConversionClassifier.IsFree(argument, constraint, interner) && !ConversionRelation.CopiesAClone(argument, constraint)
                && !InheritedAbstracts.Withholds(argument, constraint),
            _ => false,
        };
    }

    /// <summary>
    /// Null when the closing put a type that already failed into the constraint, as a sibling argument
    /// that did not resolve does: that type was reported where it was written.
    /// </summary>
    internal static TypeParameterConstraint? Closed(
        TypeParameterConstraint declared, TypeSubstitution closing, TypeInterner interner)
    {
        switch(declared)
        {
            case TypeConstraint typed:
                var required = closing.Apply(typed.ConstraintType, interner);
                return Failed(required) ? null : new TypeConstraint(required);

            case ConstructorConstraint constructor:
                var signature = constructor.ParameterTypes.Select(type => closing.Apply(type, interner)).ToList();
                return signature.Exists(Failed) ? null : new ConstructorConstraint(signature);

            default:
                return declared;
        }
    }

    private static bool Failed(IMistType type)
    {
        return type switch
        {
            ErrorType => true,
            ConstructedType constructed => constructed.TypeArguments.Any(Failed),
            UnionType union => union.Constituents.Any(Failed),
            ITupleType tuple => tuple.ElementTypes.Any(Failed),
            FunctionType function => function.ParameterTypes.Any(Failed) || Failed(function.ReturnType),
            RefinedType refined => Failed(refined.BaseType),
            _ => false,
        };
    }

    private static bool Keyword(TypeParameterConstraintKind kind, IMistType argument, IMistType definition, CloneDerivation clones)
    {
        return kind switch
        {
            TypeParameterConstraintKind.Class => ReferenceShape(argument) is TypeParameter parameter
                ? ConstraintEntailment.GuaranteesKeyword(parameter, kind)
                : EnumClosings.IsStoredInPlace(argument) || !IsValueShape(argument),
            TypeParameterConstraintKind.Struct => (IsValueShape(argument) || EnumClosings.IsStoredInPlace(argument)) && !OptionalUnion.IsOptional(WithoutRefinement(argument)),
            TypeParameterConstraintKind.Stampable => argument is TypeParameter { IsPack: true } pack
                ? pack.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable)
                : Stampability.IsStampable(argument),
            TypeParameterConstraintKind.Readonly => IsReadonlyArgument(argument),
            TypeParameterConstraintKind.Mutable => !Declarations.IsReadonly(definition),
            TypeParameterConstraintKind.Owned => Owned(argument, clones) && OwnedTypes.DisciplineOf(argument) == SubstructuralDiscipline.None,
            TypeParameterConstraintKind.Linear => Owned(argument, clones) && !OwnedTypes.UndroppedTuple(argument) && OwnedTypes.AdmitsDiscipline(SubstructuralDiscipline.Linear, OwnedTypes.DisciplineOf(argument)),
            TypeParameterConstraintKind.Affine => Owned(argument, clones) && !OwnedTypes.UndroppedTuple(argument) && OwnedTypes.AdmitsDiscipline(SubstructuralDiscipline.Affine, OwnedTypes.DisciplineOf(argument)),
            TypeParameterConstraintKind.Relevant => !OwnedTypes.UndroppedTuple(argument) && OwnedTypes.AdmitsDiscipline(SubstructuralDiscipline.Relevant, OwnedTypes.DisciplineOf(argument)),
            TypeParameterConstraintKind.Copied => OwnedTypes.ReadOf(argument, clones) == StoredRead.CopyOrAlias,
            TypeParameterConstraintKind.Default => StorageDefaults.HasDefault(argument),
            _ => true,
        };
    }

    private static bool IsReadonlyArgument(IMistType type)
    {
        return type switch
        {
            MemberType or ConstructedType { Definition: MemberType } => Declarations.IsReadonly(type),
            RefinedType refined => IsReadonlyArgument(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsReadonlyArgument(aliased),
            UnionType union => union.Constituents.All(constituent => OptionalUnion.IsVoid(constituent) || IsReadonlyArgument(constituent)),
            ITupleType tuple => tuple.ElementTypes.All(IsReadonlyArgument),
            SpreadType spread => IsReadonlyArgument(spread.Operand),
            IFunctionType function => function.IsPure,
            TypeParameter parameter => parameter.HasInvalidConstraints
                || parameter.ConstraintsList.Exists(constraint => constraint is TypeConstraint bound && Failed(bound.ConstraintType))
                || ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Readonly),
            _ => true,
        };
    }

    private static bool IsValueShape(IMistType type)
    {
        return WithoutRefinement(type) switch
        {
            ConstructedType constructed => IsValueShape(constructed.Definition),
            StructType or EnumType { Assembly.Kind: MistAssemblyKind.Ambient } or ITupleType => true,
            UnionType union => OptionalUnion.InnerType(union) is not { } inner || IsValueShape(inner),
            TypeParameter parameter => parameter.ConstraintsList.Exists(constraint =>
                constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable }),
            _ => false,
        };
    }

    private static IMistType ReferenceShape(IMistType type)
    {
        var shape = WithoutRefinement(type);
        return OptionalUnion.InnerType(shape) is { } inner ? ReferenceShape(inner) : shape;
    }

    private static IMistType WithoutRefinement(IMistType type)
    {
        return type switch
        {
            RefinedType refined => WithoutRefinement(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => WithoutRefinement(aliased),
            _ => type,
        };
    }

    private static bool Owned(IMistType argument, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedType(argument, clones) && OwnedTypes.Holdable(argument, clones);
    }

    private static bool HasConstructor(IMistType argument, IReadOnlyList<IMistType> signature, TypeInterner? interner)
    {
        if(signature.Count == 0)
        {
            argument = WithoutRefinement(argument);
            if(OptionalUnion.InnerType(argument) is { } inner)
            {
                argument = WithoutRefinement(inner);
                if(IsValueShape(argument))
                {
                    return true;
                }
            }
        }

        var definition = argument is ConstructedType constructed ? constructed.Definition : argument;

        if(definition is ClassType { IsAbstract: true })
        {
            return false;
        }

        if(definition is ITupleType tuple)
        {
            return signature.Count == 0 || (tuple.ElementTypes.Count == signature.Count
                && tuple.ElementTypes.Zip(signature).All(pair => ConversionRelation.IsIdentity(pair.First, pair.Second)));
        }

        if(definition is not ConcreteType concrete)
        {
            return signature.Count == 0 && definition switch
            {
                UnionType or UnknownType or EnumType { Assembly.Kind: MistAssemblyKind.Ambient } => true,
                TypeParameter parameter => parameter.ConstraintsList.Exists(constraint => constraint is ConstructorConstraint { ParameterTypes.Count: 0 }),
                _ => false,
            };
        }

        if(signature.Count == 0 && !concrete.HasRequiredMembers && HasImplicitParameterlessConstructor(argument, concrete))
        {
            return true;
        }

        var substitution = TypeSubstitution.ForReceiver(argument as ConstructedType);
        return ConstructorConstraintSelection.Find(concrete, substitution, signature, interner) is { } constructor
            && (!concrete.HasRequiredMembers || constructor.SetsRequiredMembers);
    }

    private static bool HasImplicitParameterlessConstructor(IMistType argument, ConcreteType definition)
    {
        if(definition is StructType)
        {
            return !definition.ConstructorsList.Exists(constructor =>
                !constructor.Modifiers.IsStatic && constructor.ParametersList.Count == 0);
        }

        if(definition.IsIntrinsic || definition.Assembly.Kind == MistAssemblyKind.Ambient)
        {
            return TaskResult.IsValueTask(argument);
        }

        return !definition.Modifiers.IsStatic && Defaultability.HasImplicitConstructor(argument);
    }

}