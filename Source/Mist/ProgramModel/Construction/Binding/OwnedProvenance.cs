using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Where an owned position gets its value, and what to do when the source does not already own one.
/// An owned reference promises an INDEPENDENT value, so a source that something else still holds has to
/// be copied -- otherwise the two names alias and mutating either is visible through the other. A field is never
/// copied for an owned destination: the move out of it is refused (ownership-v3 Requirement 9.1), and the copy is
/// written as <c>Clone()</c>. A local whose tier is inferred may still take a pending one, and a struct's copy is a
/// construction (6.6).
/// </summary>
internal static class OwnedProvenance
{
    public static Expression At(CloneDerivation clones, OwnershipKind target, Expression source, bool byReference = false, LocalVariable? into = null)
    {
        if(into is not null && LocalOwnership.IsCandidate(into, clones))
        {
            target = OwnershipKind.Owned;
        }
        else
        {
            into = null;
        }

        if(byReference || target is OwnershipKind.Frozen or OwnershipKind.Borrowed || OwnedTypes.IsCopyable(source.Type, clones))
        {
            return source;
        }

        if(target == OwnershipKind.Owned && Bare(source) is SwitchExpression or CoalesceExpression
            && OwnershipAnalyzer.Selected(source).Any(Owns) && !OwnershipAnalyzer.Selected(source).All(Owns))
        {
            return Leafwise(clones, source, into);
        }

        if(target == OwnershipKind.Owned && Bare(source) is var operand && !ReferenceEquals(operand, source) && operand is not (SwitchExpression or CoalesceExpression)
            && !Owns(operand) && Clonable(clones, operand.Type))
        {
            return Rewrapped(source, At(clones, target, operand, into: into));
        }

        var copied = OptionalUnion.InnerType(source.Type) is { } held && Clonable(clones, held) ? held : source.Type;
        if(!Clonable(clones, copied) && !(LeafType(source) is { } leaf && Clonable(clones, leaf)))
        {
            return target == OwnershipKind.Owned && !Selects(Unwrapped(source), Owns)
                && ResultTransfers.Discipline(source.Type) == SubstructuralDiscipline.None
                && OwnedStructCopies.Of(source.Type, clones).Required
                    ? Pending(new CloneExpression(source.Node, source, copiesOwnedFields: true), into, clones)
                    : source;
        }

        return target == OwnershipKind.Owned && !Selects(Bare(source), Owns) && (into is not null || !ReadsSlot(source) || ThisTiers.IsValue(copied))
            ? Pending(new CloneExpression(source.Node, source), into, clones)
            : source
            ;
    }

    /// <summary>
    /// A selection that may yield a value it owns moves that value, so each leaf gets its own treatment: a lease is cloned
    /// where it is selected, and an optional lease is cloned lifted, only when it holds a value.
    /// </summary>
    private static Expression Leafwise(CloneDerivation clones, Expression value, LocalVariable? into)
    {
        return Bare(value) switch
        {
            SwitchExpression choice => Rewrapped(value, new SwitchExpression(choice.Node, choice.Scrutinee,
                [.. choice.Arms.Select(arm => new SwitchArm(arm.Node, arm.Pattern, arm.Guard, Leafwise(clones, arm.Result, into)))], choice.Type)),
            CoalesceExpression coalesce
                => Rewrapped(value, new CoalesceExpression(coalesce.Node, Leafwise(clones, coalesce.Left, into), Leafwise(clones, coalesce.Right, into), coalesce.Type)),
            _ when Owns(value) => value,
            _ => At(clones, OwnershipKind.Owned, value, into: into),
        };
    }

    private static Expression Bare(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } conversion => Bare(conversion.Operand),
            CastExpression { Operator: null, AmbiguousOperators.Count: 0 } cast => Bare(cast.Operand),
            AsExpression converted => Bare(converted.Operand),
            _ => expression,
        };
    }

    private static Expression Rewrapped(Expression wrapper, Expression selection)
    {
        return wrapper switch
        {
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } conversion
                => new ImplicitConversionExpression(conversion.Node, Rewrapped(conversion.Operand, selection), conversion.TargetType, []),
            CastExpression { Operator: null, AmbiguousOperators.Count: 0 } cast
                => new CastExpression(cast.Node, Rewrapped(cast.Operand, selection), cast.TargetType, [], cast.Type) { IsConditional = cast.IsConditional },
            AsExpression converted => new AsExpression(converted.Node, Rewrapped(converted.Operand, selection), converted.TargetType, converted.Kind, converted.Constituent, converted.Type),
            _ => selection,
        };
    }

    /// <summary>
    /// The one type every leaf of a selection has, where the selection itself is typed as the destination a .NET parameter
    /// declares, such as <c>object</c>, so it is cloned as its leaves are.
    /// </summary>
    private static IMistType? LeafType(Expression source)
    {
        if(Unwrapped(source) is not (SwitchExpression or CoalesceExpression))
        {
            return null;
        }

        var types = OwnershipAnalyzer.Selected(source).Select(leaf => OwnedTypes.Unwrapped(Unwrapped(leaf).Type)).Distinct(ReferenceEqualityComparer.Instance).ToList();
        return types is [IMistType only] ? only : null;
    }

    private static CloneExpression Pending(CloneExpression clone, LocalVariable? into, CloneDerivation clones)
    {
        if(Unwrapped(Referred(clone.Source)) is LocalReferenceExpression { Local: var from } && (LocalOwnership.IsCandidate(from, clones)
            || (from is { IsContextBound: true, IsRef: false, Ownership: OwnershipKind.Unrestricted } && OwnedTypes.IsOwnedValue(from.Type, clones))))
        {
            return new CloneExpression(clone.Node, clone.Source, clone.CopiesOwnedFields) { PendingInto = into, PendingFrom = from };
        }

        if(into is null)
        {
            return OwnershipAnalyzer.Selected(clone.Source).Any(leaf => leaf is ThisExpression or LocalReferenceExpression { Local.IsReceiver: true }
                || (leaf is LocalReferenceExpression { Local: var selected } && LocalOwnership.IsCandidate(selected, clones)))
                ? new CloneExpression(clone.Node, clone.Source, clone.CopiesOwnedFields) { PendingSelf = true }
                : clone;
        }

        return new CloneExpression(clone.Node, clone.Source, clone.CopiesOwnedFields) { PendingInto = into };
    }

    public static bool ThroughView(Expression source)
    {
        var root = HolderRoot(source);
        return !ReferenceEquals(root, Unwrapped(source)) && IsView(root);
    }

    private static Expression HolderRoot(Expression path)
    {
        var current = Unwrapped(path);

        while(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver })
        {
            current = Unwrapped(receiver);
        }

        return current;
    }

    private static bool IsView(Expression root)
    {
        return root switch
        {
            SwitchExpression or CoalesceExpression => OwnershipAnalyzer.Selected(root).All(leaf => IsView(HolderRoot(leaf))),
            LocalReferenceExpression { Local: var local } => local.Ownership == OwnershipKind.Frozen || local is { IsRef: true, IsReadonly: true } || local.Parameter is { Modifier: { IsRef: true, IsReadonly: true } },
            ThisExpression { DeclaredTier: ThisTier.Frozen or ThisTier.ReadonlyRef } => true,
            _ => false,
        };
    }

    private static bool ReadsSlot(Expression source)
    {
        return OwnershipAnalyzer.Selected(source).Any(leaf => leaf switch
        {
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } or MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } => !ThroughView(leaf),
            LocalReferenceExpression { Local.Parameter.Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } } => true,
            _ => false,
        });
    }

    private static bool Selects(Expression source, Func<Expression, bool> owns)
    {
        return owns(source) || (Unwrapped(source) is SwitchExpression or CoalesceExpression && OwnershipAnalyzer.Selected(source).All(owns));
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
            CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
            AsExpression converted => Unwrapped(converted.Operand),
            _ => expression,
        };
    }

    public static IReadOnlyList<Expression> AtParameters(
        CloneDerivation clones, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, object? callee, IReadOnlyList<bool>? writtenRef = null)
    {
        if(parameters is null)
        {
            return arguments;
        }

        var adjusted = new List<Expression>(arguments.Count);

        for(var i = 0; i < arguments.Count; i++)
        {
            var parameter = i < parameters.Count ? parameters[i] : ForeignMembers.Is(callee) ? CallArguments.ParameterAt(parameters, i) : null;
            var taken = parameter is null ? default : ForeignMembers.Taken(parameter, callee, arguments[i], clones, writtenRef is not null && i < writtenRef.Count && writtenRef[i]);
            adjusted.Add(parameter is null ? arguments[i]
                : LendsClone(clones, parameter, taken, arguments[i]) ? new CloneExpression(arguments[i].Node, arguments[i], copiesOwnedFields: true)
                : At(clones, taken.Ownership, arguments[i], taken.IsRef));
        }

        return adjusted;
    }

    public static IReadOnlyList<Expression> Lent(CloneDerivation clones, IReadOnlyList<Expression> operands, IReadOnlyList<Parameter>? parameters)
    {
        return parameters is null ? operands : [.. operands.Select((operand, i) => i < parameters.Count && LendsClone(clones, parameters[i], parameters[i].Modifier, operand)
            ? new CloneExpression(operand.Node, operand, copiesOwnedFields: true)
            : operand)];
    }

    private static bool LendsClone(CloneDerivation clones, Parameter parameter, ParameterModifier taken, Expression argument)
    {
        return taken is { IsRef: false, Ownership: OwnershipKind.Borrowed } && parameter.Modifier.Ownership == OwnershipKind.Borrowed
            && !LendingConvention.ByLocation(parameter) && LendingConvention.Of(argument.Type, clones) == LendForm.Clone
            && Unwrapped(argument) is not DefaultExpression && !(Owns(argument) && Unwrapped(argument) is not (LocalReferenceExpression or MemberAccessExpression));
    }

    public static OwnershipKind StoreTier(Expression target, Expression value, CloneDerivation clones)
    {
        return (target is ThisExpression && OwnedTypes.IsOwnedValue(value.Type, clones)) || (ForeignMembers.Setter(target) is not null && ForeignMembers.Moves(value, clones))
            ? OwnershipKind.Owned
            : OwnershipOf(target, clones);
    }

    /// <summary>
    /// What a store through a <c>ref</c> local writes: the local, field or field path its declaration names, through any
    /// number of ref locals, so the store clones exactly when the same store written there would. A referent of any other
    /// shape, a ref-returning member's place, stays the ref local, which holds an owned value.
    /// </summary>
    public static Expression Referred(Expression target, Func<LocalVariable, Expression?>? referentOf = null)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var current = target;

        while(Unwrapped(current) is LocalReferenceExpression { Local: { IsRef: true, IsReadonly: false, Parameter: null } alias } && seen.Add(alias)
            && (referentOf?.Invoke(alias) ?? alias.Referent) is { } named && Unwrapped(named) is LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult })
        {
            current = Unwrapped(named);
        }

        return current;
    }

    public static OwnershipKind EntryTier(
LookupResult? found, Expression value, CloneDerivation clones)
    {
        return found is PropertyResult { Property: var property } && ForeignMembers.Is(property) && ForeignMembers.Moves(value, clones)
            ? OwnershipKind.Owned
            : OwnershipOf(found, holder: null, clones);
    }

    public static OwnershipKind OwnershipOf(Expression target, CloneDerivation clones)
    {
        return target switch
        {
            LocalReferenceExpression { Local: { IsRef: false } local } => local.Ownership,
            LocalReferenceExpression { Local: { IsRef: true, IsReadonly: false, Parameter: null } alias } when OwnedTypes.IsOwnedValue(alias.Type, clones) => OwnershipKind.Owned,
            LocalReferenceExpression { Local: { IsRef: true, Parameter.Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } } slot } when OwnedTypes.IsOwnedValue(slot.Type, clones) => OwnershipKind.Owned,
            FieldReferenceExpression { Field: var field } => IsOwnedSlot(field, field.DeclaringType, clones) ? OwnershipKind.Owned : OwnershipKind.Unrestricted,
            MemberAccessExpression { Member: var member, Receiver: var receiver } => OwnershipOf(member, receiver.Type, clones),
            _ => OwnershipKind.Unrestricted,
        };
    }

    public static OwnershipKind OwnershipOf(LookupResult? member, IMistType? holder, CloneDerivation clones)
    {
        return member switch
        {
            FieldResult { Field: var field } when IsOwnedSlot(field, holder, clones) => OwnershipKind.Owned,
            _ => OwnershipKind.Unrestricted,
        };
    }

    public static bool IsOwnedSlot(Field field, IMistType? holder, CloneDerivation clones)
    {
        return OwnedSlots.IsOwned(field, holder, clones);
    }

    /// <summary>
    /// Whether the source hands over a value nothing else may still be reading.
    /// </summary>
    private static bool Owns(Expression source)
    {
        return source switch
        {
            NewExpression or CloneExpression or ArrayCreationExpression or ReplaceExpression or TupleLiteralExpression or VoidLiteralExpression or DefaultExpression => true,

            // An EXPLICIT clone is owned provenance, so a written `x.Clone()` assigned to an owned
            // binding is not copied a second time.
            InvocationExpression { Method.Name: "Clone", Method.ParametersList.Count: 0 } => true,

            // BOTH SPELLINGS, because `owned` on a return reaches the model two ways. The Modifier rule
            // sits ahead of the ownership specifier and admits `owned`, so it is normally taken as a
            // modifier and lands on IsOwned; ReturnOwnership is where it arrives when it is not.
            InvocationExpression { Method.Modifiers.IsOwned: true } => true,
            InvocationExpression { Method.ReturnOwnership: OwnershipKind.Owned } => true,
            InvocationExpression when TaskSources.Consumed(source) => true,
            CastExpression { Operator: { } called } => Yields(called),
            ImplicitConversionExpression { Operator: { } called } => Yields(called),
            LocalReferenceExpression { Local.Ownership: OwnershipKind.Owned } => true,
            LocalReferenceExpression { Local: { IsRef: true, IsReadonly: false, Parameter: null } } when Referred(source) is var named && !ReferenceEquals(named, source) => Owns(named),
            MemberAccessExpression { Member: null, IsFailed: false, Receiver: LocalReferenceExpression { Local.Ownership: OwnershipKind.Owned } } spread
                when !ReferenceEquals(spread.Node, spread.Receiver.Node) => true,
            _ => false,
        };
    }

    /// <summary>
    /// A plain <see cref="CastOperator.CopiesClone"/> conversion, not <see cref="CastOperator.CopiesDerivedClone"/>,
    /// is not owned: its field-by-field copy shares the operand's fields.
    /// </summary>
    public static bool Yields(CastOperator conversion)
    {
        return conversion.ClonesThrough is not null
            || conversion.CopiesDerivedClone
            || conversion.Modifiers.IsOwned
            || conversion.ReturnOwnership == OwnershipKind.Owned;
    }

    /// <summary>
    /// Whether the type offers the clone. Read off a declared <c>Clone</c> rather than off conformance
    /// to Standard's IClonable, so a type that declares one directly is not made to name the abstract
    /// as well -- what emission needs is a member to call.
    /// </summary>
    private static bool Clonable(CloneDerivation clones, IMistType type)
    {
        var definition = type is ConstructedType constructed ? constructed.Definition : type;

        // AN INTRINSIC TYPE IS NOT CLONED, deliberately. Standard's String declares a Clone so it can
        // satisfy the abstract, but the member is the target's and the CLR's returns object; and a copy
        // of an immutable value is indistinguishable from the value, so the clone buys no independence.
        // A derived Clone is called only where the instantiation itself derives and holds something changeable,
        // and never in place of the move a linear, affine or relevant value makes by its own discipline.
        return definition switch
        {
            ConcreteType { IsIntrinsic: true } => false,
            ConcreteType { DerivedClone: not null } => ResultTransfers.Discipline(type) == SubstructuralDiscipline.None && clones.Judge(type).Kind == CloneKind.Derived,
            MemberType member => CloneDerivation.DeclaresClone(member),
            TypeParameter parameter => OwnedTypes.ConstrainedOwned(parameter)
                && (CloneDerivation.ClonableBound(parameter) is not null || (OwnedTypes.ClassBound(parameter) is { } bound && Clonable(clones, bound))),
            _ => false,
        };
    }
}