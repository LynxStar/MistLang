using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum Origin
{
    Own,
    Frozen,
    External,
}

internal enum ScopeKind
{
    Pure,
    Local,
    LocalReadonly,
    Readonly,
}

/// <summary>
/// Purity's Origins design is flow-insensitive: ownership must hold at every use. Closures
/// inherit capture provenance and Requirement 16.4 readability from their enclosing scope; a
/// pure-function conversion treats captures as External inputs. A root lambda is its own
/// scope, with parameters as inputs.
/// Struct copies share reference fields, so only construction treats owned fields as its own;
/// a null holder type in <see cref="Through(Origin, Field, IMistType)"/> denotes an owning
/// reference. Readonly promises no member writes, not that held state is unchangeable
/// (readonly-contexts base rule 12). Intrinsics lack inspectable fields and are trusted;
/// abstract types can have arbitrary implementations.
/// </summary>
internal sealed class Origins
{
    private readonly Origins? enclosing;
    private readonly Func<object, bool>? keepsReceiver;
    private readonly bool assumeExternalThis;
    private readonly Signatures? signatures;
    private readonly bool capturesAreInputs;
    private readonly IMistType? thisType;
    private readonly OriginSurvey survey;
    private readonly HashSet<LocalVariable> fresh = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> tracingRefOrigins = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Origin> captures = new(ReferenceEqualityComparer.Instance);

    public Origins(object root, object? member, ScopeKind kind, Origins? enclosing = null, bool capturesAreInputs = false,
        Func<object, bool>? keepsReceiver = null, Signatures? signatures = null, bool assumeExternalThis = false)
    {
        Kind = kind;
        Member = member;
        this.enclosing = enclosing;
        this.keepsReceiver = keepsReceiver ?? enclosing?.keepsReceiver;
        this.assumeExternalThis = assumeExternalThis;
        this.signatures = signatures ?? enclosing?.signatures;
        this.capturesAreInputs = capturesAreInputs;
        IsClosure = enclosing is not null && root is LambdaExpression or LocalFunctionStatement;
        thisType = enclosing is not null ? enclosing.thisType : ThisTypeOf(member);

        survey = FlowGraphs.Shared.SurveyOf(root, IsClosure);
        fresh.UnionWith(survey.Values.Keys.Where(local => !survey.Aliased.Contains(local) && !local.IsRef));
        KeepFresh();
    }

    public ScopeKind Kind { get; }

    public object? Member { get; }

    public bool IsClosure { get; }

    public Origin This => IsClosure ? ThisOfClosure() : ThisOfMember();

    public Origin Of(Expression expression)
    {
        if(ResultTransfers.Source(expression) is { } transferred)
        {
            return Of(transferred);
        }

        return expression switch
        {
            NewExpression allocation when IsView(allocation.Type) => Origin.External,
            NewExpression allocation => OwnedTypes.IsValue(allocation.Type) || KeepsAllocation(allocation) ? Origin.Own : Origin.External,
            CloneExpression clone => OfClone(clone),
            ArrayCreationExpression or ArrayLiteralExpression or TupleLiteralExpression
                or AnonymousObjectExpression or StackallocExpression or LambdaExpression
                or DefaultExpression or LiteralExpression or RegexLiteralExpression or InterpolatedStringExpression
                or VoidLiteralExpression or RangeExpression or TypeLiteralExpression or FlagsLiteralExpression
                or UnboundLambdaExpression or UnboundContextualExpression => Origin.Own,
            TypeReferenceExpression or NamespaceReferenceExpression or MethodGroupExpression
                or MethodReferenceExpression or FunctionReferenceExpression => Origin.External,
            InvocationExpression call when ReturnsOwned(call) => OfOwnedReturn(call),
            InvocationExpression { Arguments: [var source] } call when BorrowedElements.IsRelocation(call.Method) => Of(source),
            InvocationExpression { Method: { } called } when IsVerifiedClone(called) => Origin.Own,
            InvocationExpression call when ResultTransfers.Payloads(call.Type).Count > 0
                => IsUnchangeable(call.Type) || ResultTransfers.Discipline(call.Type) != SubstructuralDiscipline.None ? Origin.Own : Origin.External,
            InvocationExpression { Signature.Modifiers.IsRef: true } or IndexExpression { Indexer.Modifiers.IsRef: true }
                or MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } }
                or PropertyReferenceExpression { Property.Modifiers.IsRef: true } => OfReferent(expression),
            ImplicitConversionExpression { Operator: null } conversion => Of(conversion.Operand),
            ImplicitConversionExpression { Operator: { } called } conversion when OwnedProvenance.Yields(called) => OfOwnedConversion(called, conversion.Operand),
            CastExpression { Operator: null } cast => Narrows(cast.Operand.Type, cast.Type) ? Origin.External : Of(cast.Operand),
            CastExpression { Operator: { } called } cast when OwnedProvenance.Yields(called) => OfOwnedConversion(called, cast.Operand),
            AsExpression converted => Narrows(converted.Operand.Type, converted.Type) ? Origin.External : Of(converted.Operand),
            SpreadExpression spread => Of(spread.Operand),
            SpreadSourceExpression source => Of(source.Operand),
            SpreadSourceReadExpression read => Of(read.Source),
            AssignmentExpression assignment => Of(assignment.Value),
            ReplaceExpression replace => OwnedTypes.IsOwnedValue(replace.Slot.Type, OwnedSlots.Clones) ? Origin.Own : Of(replace.Slot),
            SwapExpression => Origin.Own,
            CoalesceExpression coalesce => Worst(Of(coalesce.Left), Of(coalesce.Right)),
            SwitchExpression chosen => chosen.Arms.Select(arm => Of(arm.Result)).Aggregate(Origin.Own, Worst),
            LocalReferenceExpression local => OfLocal(local.Local),
            ThisExpression => This,
            FieldReferenceExpression field => Through(This, field.Field, thisType),
            MemberAccessExpression { Member: FieldResult found } access => Through(
                OwnedTypes.IsValue(found.Field.Type) ? OfStorage(access.Receiver) : Of(access.Receiver), found.Field, HolderTypeOf(access.Receiver)),
            MemberAccessExpression { Member: EnumMemberResult } variant => IsUnchangeable(variant.Type) ? Origin.Own : Origin.External,
            BackingFieldReferenceExpression backing => Through(This, backing.Property),
            IndexExpression { Indexer: null } element => OwnedTypes.IsValue(element.Type) ? Of(element.Receiver) : Origin.External,
            _ => OwnedTypes.IsValue(expression.Type) && !IsView(expression.Type) ? Origin.Own : Origin.External,
        };
    }

    /// <summary>
    /// Whose the elements of a tuple are, which <see cref="Of(Expression)"/> cannot say: a tuple copied by value may still
    /// hold objects the scope does not own, so storing it asks that question and reading an element asks this one.
    /// </summary>
    public Origin OfStorage(Expression expression)
    {
        if(!HoldsElements(expression.Type))
        {
            return Of(expression);
        }

        return expression switch
        {
            LocalReferenceExpression local => OfLocal(local.Local, asStorage: true),
            FieldReferenceExpression field => ThroughStorage(This, field.Field, thisType),
            MemberAccessExpression { Member: FieldResult found } access => ThroughStorage(OfStorage(access.Receiver), found.Field, HolderTypeOf(access.Receiver)),
            BackingFieldReferenceExpression { Property.Modifiers.IsStatic: false } => This,
            IndexExpression { Indexer: null } element => Of(element.Receiver),
            InvocationExpression { Signature.Modifiers.IsRef: true } or IndexExpression { Indexer.Modifiers.IsRef: true }
                or MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } }
                or PropertyReferenceExpression { Property.Modifiers.IsRef: true } => OfReferent(expression),
            InvocationExpression or PropertyReferenceExpression or MemberAccessExpression { Member: PropertyResult }
                or ExtensionPropertyAccessExpression or IndexExpression => Origin.Own,
            ImplicitConversionExpression { Operator: null } conversion => OfStorage(conversion.Operand),
            AssignmentExpression assignment => OfStorage(assignment.Value),
            CoalesceExpression coalesce => Worst(OfStorage(coalesce.Left), OfStorage(coalesce.Right)),
            SwitchExpression chosen => chosen.Arms.Select(arm => OfStorage(arm.Result)).Aggregate(Origin.Own, Worst),
            _ => Of(expression),
        };
    }

    public static Origin ThroughStorage(Origin holder, Field field, IMistType? holderType)
    {
        return HoldsElements(field.Type) && !field.Modifiers.IsStatic ? holder : Through(holder, field, holderType);
    }

    public static bool HoldsElements(IMistType type)
    {
        return OwnedTypes.Unwrapped(type) is ITupleType || HeldInOptional(type);
    }

    /// <summary>
    /// An optional of a value is that value or nothing, copied whole (optional-types Requirement 7.1), so nothing changes it
    /// in place. Any other union boxes the value, and a reference to the same box can change it.
    /// </summary>
    public static bool HeldInOptional(IMistType type)
    {
        return OptionalUnion.InnerType(Requirement.Unrefined(type)) is { } inner && OwnedTypes.IsValueHolder(inner) && !IsView(inner);
    }

    private void KeepFresh()
    {
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var local in fresh.ToList())
            {
                if(survey.Values[local].Exists(value => Of(value) != Origin.Own))
                {
                    _ = fresh.Remove(local);
                    changed = true;
                }
            }
        }
    }

    private bool KeepsAllocation(NewExpression allocation)
    {
        return PurityJudge.ConstructorOf(allocation) is not { } constructor || keepsReceiver?.Invoke(constructor) == true;
    }

    public static Origin Through(Origin holder, Field field, IMistType? holderType)
    {
        if(field.Modifiers.IsStatic)
        {
            return Origin.External;
        }

        if(OwnedTypes.IsValue(field.Type))
        {
            return IsView(field.Type) ? Origin.External : holder;
        }

        return (OwnedProvenance.IsOwned(field) || (holder != Origin.External && FlowGraphs.Shared.InstanceArrays.Controls(field)))
            && (holderType is null || !OwnedTypes.IsValue(holderType)) ? holder : Origin.External;
    }

    public static Origin Through(Origin holder, Property property)
    {
        return !property.Modifiers.IsStatic && OwnedTypes.IsValue(property.Type) ? holder : Origin.External;
    }

    public static bool IsView(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => IsView(aliased),
            RefinedType refined => IsView(refined.BaseType),
            ConstructedType constructed => IsView(constructed.Definition),
            _ => type is StructType { IsRef: true } or StructType { IsIntrinsic: true, Modifiers.IsReadonly: false },
        };
    }

    private IMistType? HolderTypeOf(Expression receiver)
    {
        return receiver is ThisExpression ? thisType : receiver.Type;
    }

    private static IMistType? ThisTypeOf(object? member)
    {
        var declaring = member switch
        {
            Constructor => null,
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };

        return declaring is { } type && OwnedTypes.IsValue(type) ? type : null;
    }

    public static Origin Worst(Origin left, Origin right)
    {
        return left > right ? left : right;
    }

    public bool InitializesStatics(MistType? declaring)
    {
        return declaring is not null && Member switch
        {
            TypeInitializer initializer => ReferenceEquals(initializer.Type, declaring),
            Constructor { Modifiers.IsStatic: true } constructor => ReferenceEquals(constructor.DeclaringType, declaring),
            _ => false,
        };
    }

    public bool IsOwnBinding(LocalVariable local)
    {
        return !IsClosure || survey.Own.Contains(local);
    }

    public bool IsInput(LocalVariable local)
    {
        return IsClosure ? survey.Own.Contains(local) && !survey.Declared.Contains(local) : !survey.Declared.Contains(local);
    }

    public bool ReadableCapture(LocalVariable local)
    {
        if(IsClosure && !survey.Own.Contains(local))
        {
            return enclosing!.ReadableCapture(local);
        }

        return !survey.Assigned.Contains(local) && (local.IsReadonly || !survey.Aliased.Contains(local));
    }

    private bool ElementsWritten(LocalVariable local)
    {
        return IsClosure && !survey.Own.Contains(local) ? enclosing!.ElementsWritten(local) : survey.ElementsWritten.Contains(local);
    }

    public Origin OfCaptures(object closure)
    {
        if(captures.TryGetValue(closure, out var known))
        {
            return known;
        }

        var origin = OfCaptures(closure, new HashSet<object>(ReferenceEqualityComparer.Instance));
        captures[closure] = origin;
        return origin;
    }

    private Origin OfCaptures(object closure, HashSet<object> visited)
    {
        if(!visited.Add(closure))
        {
            return Origin.Own;
        }

        var (parameters, inside) = closure switch
        {
            LambdaExpression lambda => (lambda.Parameters, Captures.Inside(lambda)),
            LocalFunctionStatement function => (function.Parameters, Captures.Inside(function)),
            _ => throw new InvalidOperationException($"ICE: {closure.GetType().Name} is not a closure."),
        };

        var names = Captures.OwnNames(parameters, inside);
        var origin = Origin.Own;

        foreach(var node in inside)
        {
            var captured = node switch
            {
                LocalReferenceExpression reference when !names.Contains(reference.Local) => OfLocal(reference.Local, asStorage: IsUnchangeable(reference.Local.Type)),
                ThisExpression or FieldReferenceExpression or PropertyReferenceExpression or BackingFieldReferenceExpression => This,
                InvocationExpression { Method: { DeclaringType: not null, Modifiers.IsStatic: false } } call when Operands.ReceiverOf(call) is null => This,
                InvocationExpression { Method: { DeclaringType: null } called } when FunctionOf(called) is { } function => OfCaptures(function, visited),
                InvocationExpression { Method: null, Receiver: LocalReferenceExpression { Local: var holder } } when LambdaHeldBy(holder) is { } held => OfCaptures(held, visited),
                _ => Origin.Own,
            };

            origin = Worst(origin, captured);
        }

        return origin;
    }

    public LocalFunctionStatement? FunctionOf(Method method)
    {
        return survey.Functions.TryGetValue(method, out var function) ? function : enclosing?.FunctionOf(method);
    }

    public LambdaExpression? LambdaHeldBy(LocalVariable local)
    {
        return survey.HeldLambdas.TryGetValue(local, out var lambda) ? lambda : enclosing?.LambdaHeldBy(local);
    }

    public static bool IsUnchangeable(IMistType type)
    {
        return IsUnchangeable(type, new HashSet<MemberType>(ReferenceEqualityComparer.Instance));
    }

    private static bool IsUnchangeable(IMistType type, HashSet<MemberType> visiting)
    {
        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return payloads.All(payload => IsUnchangeable(payload, visiting));
        }

        return type switch
        {
            LiftedType lifted => IsUnchangeable(lifted.Type, visiting),
            UnionType union => union.Constituents.All(constituent => IsUnchangeable(constituent, visiting)),
            INamedTupleType named => IsUnchangeable(named.Underlying, visiting),
            ITupleType tuple => tuple.ElementTypes.All(element => IsUnchangeable(element, visiting)),
            TypeAlias { AliasedType: { } aliased } => IsUnchangeable(aliased, visiting),
            RefinedType refined => IsUnchangeable(refined.BaseType, visiting),
            Newtype { SourceType: { } source } => IsUnchangeable(source, visiting),
            _ when OwnedTypes.IsValue(type) => !IsView(type),
            _ when EnumClosings.Underlying(type) is { } underlying => IsUnchangeable(underlying, visiting),
            _ when OptionalUnion.IsVoid(type) || IsString(type) || EnumClosings.Declared(type) is not null => true,
            _ => Declarations.IsReadonly(type) && HoldsNothingChangeable(type, visiting),
        };
    }

    private static bool HoldsNothingChangeable(IMistType type, HashSet<MemberType> visiting)
    {
        var constructed = type as ConstructedType;

        switch(constructed?.Definition ?? type)
        {
            case ConcreteType { IsIntrinsic: true }:
                return true;

            case ConcreteType concrete when visiting.Add(concrete):
                var fields = concrete.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => field.Type);
                var properties = concrete.PropertiesList.Where(property => property is { HasBackingStorage: true, Modifiers.IsStatic: false }).ToList();

                return properties.TrueForAll(property => property.Setter is null or { IsInit: true })
                    && fields.Concat(properties.Select(property => property.Type))
                        .All(held => IsUnchangeable(Closed(held, concrete, constructed), visiting));

            case ConcreteType:
                return true;

            default:
                return false;
        }
    }

    private static IMistType Closed(IMistType declared, ConcreteType definition, ConstructedType? constructed)
    {
        var index = declared is TypeParameter parameter ? definition.TypeParametersList.IndexOf(parameter) : -1;

        return constructed is not null && index >= 0 && index < constructed.TypeArguments.Count ? constructed.TypeArguments[index] : declared;
    }

    private static bool IsString(IMistType type)
    {
        return string.Equals(type.FullyQualifiedName, WellKnownTypes.String.FullyQualifiedName, StringComparison.Ordinal);
    }

    public static bool Shares(IMistType type, HashSet<StructType>? visiting = null)
    {
        return type switch
        {
            StructType { IsIntrinsic: true } => false,
            StructType structure => (visiting ??= new(ReferenceEqualityComparer.Instance)).Add(structure)
                && structure.FieldsList.Any(field => !field.Modifiers.IsStatic && Shares(field.Type, visiting)),
            ITupleType tuple => tuple.ElementTypes.Any(element => Shares(element, visiting)),
            _ => OwnedTypes.IsValue(type) || !IsUnchangeable(type),
        };
    }

    private static bool ReturnsOwned(InvocationExpression call)
    {
        return call.Method is { } method && ReturnsOwned(method);
    }

    private static bool ReturnsOwned(Method method)
    {
        return method.Modifiers.IsOwned || method.ReturnOwnership == OwnershipKind.Owned;
    }

    // A verified Fresh Clone() result is the scope's own, as a construction is (ownership-v3 Requirement 6.4). A written
    // Clone() counts once the ownership check has published its signature, so none does while that check is being made.
    private static bool IsVerifiedClone(Method method)
    {
        return CloneCalls.IsVerified(method, FlowGraphs.Shared.Check()?.Signatures);
    }

    private Origin OfOwnedReturn(InvocationExpression call)
    {
        if(call.Method is not { DeclaredThisTier: ThisTier.Owned, Modifiers.IsStatic: false })
        {
            return Origin.Own;
        }

        return Operands.ReceiverOf(call) is { } receiver ? Of(receiver) : This;
    }

    private Origin OfOwnedConversion(CastOperator called, Expression operand)
    {
        return called.ClonesThrough switch
        {
            null => Origin.Own,
            { DeclaredThisTier: ThisTier.Owned } method when ReturnsOwned(method) => Of(operand),
            { } method when ReturnsOwned(method) || IsVerifiedClone(method) => Origin.Own,
            _ => Origin.External,
        };
    }

    private Origin OfClone(CloneExpression clone)
    {
        if(clone.CopiesOwnedFields || IsOwnCopy(clone.Type))
        {
            return Origin.Own;
        }

        return PurityJudge.CloneOf(clone.Type) switch
        {
            { DeclaredThisTier: ThisTier.Owned } method when ReturnsOwned(method) => Of(clone.Source),
            { } method when ReturnsOwned(method) || IsVerifiedClone(method) => Origin.Own,
            _ => Origin.External,
        };
    }

    public static bool Narrows(IMistType from, IMistType to)
    {
        return IsUnchangeable(from) && !IsUnchangeable(to);
    }

    public IEnumerable<Expression> ReferentsOf(LocalVariable local)
    {
        if(!survey.RefTargets.TryGetValue(local, out var targets))
        {
            yield break;
        }

        if(targets is [var only] && only is not LocalReferenceExpression { Local.IsRef: true })
        {
            yield return only;
            yield break;
        }

        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { local };
        var pending = new Stack<Expression>(targets);
        while(pending.TryPop(out var referent))
        {
            if(referent is LocalReferenceExpression { Local: { IsRef: true } alias } && survey.RefTargets.TryGetValue(alias, out var further))
            {
                if(seen.Add(alias))
                {
                    foreach(var target in further)
                    {
                        pending.Push(target);
                    }
                }
            }
            else
            {
                yield return referent;
            }
        }
    }

    private Origin RefOrigin(LocalVariable local, bool asStorage)
    {
        if(!tracingRefOrigins.Add(local))
        {
            return Origin.External;
        }

        try
        {
            return ReferentsOf(local).Select(referent => OfReferent(referent, asStorage)).DefaultIfEmpty(Origin.External).Aggregate(Worst);
        }
        finally
        {
            _ = tracingRefOrigins.Remove(local);
        }
    }

    public bool IsOwnedSlot(Expression referent)
    {
        return OriginSurvey.Unwrapped(referent) switch
        {
            FieldReferenceExpression field => OwnedProvenance.IsOwned(field.Field),
            MemberAccessExpression { Member: FieldResult found } => OwnedProvenance.IsOwned(found.Field),
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers: var modifiers } } => modifiers.IsRef,
            PropertyReferenceExpression { Property.Modifiers: var modifiers } => modifiers.IsRef,
            InvocationExpression { Signature.Modifiers.IsRef: true } or IndexExpression { Indexer.Modifiers.IsRef: true } => true,
            LocalReferenceExpression { Local: { IsRef: true } local } => ReferentsOf(local).Any(IsOwnedSlot),
            _ => false,
        };
    }

    public bool Escapes(LocalVariable local)
    {
        return survey.Escaped.Contains(local);
    }

    private bool InstanceIsOwn => Kind is ScopeKind.Local or ScopeKind.LocalReadonly;

    private Origin ThisOfClosure()
    {
        if(InstanceIsOwn)
        {
            return Origin.Own;
        }

        return capturesAreInputs ? Origin.External : enclosing!.This;
    }

    private Origin ThisOfMember()
    {
        if(InstanceIsOwn)
        {
            return Origin.Own;
        }

        return (Kind, Member) switch
        {
            (ScopeKind.Pure, Constructor or ConcreteType) => Origin.Own,
            (ScopeKind.Pure, Method method) when !assumeExternalThis && ReceiverLevel(method, signatures) == ThisTier.Frozen => Origin.Frozen,
            _ => Origin.External,
        };
    }

    public ThisTier LevelOf(Method method)
    {
        return ReceiverLevel(method, signatures);
    }

    public static ThisTier ReceiverLevel(Method method, Signatures? signatures = null)
    {
        return (signatures ?? FlowGraphs.Shared.Check()?.Signatures)?.Of(method).Level ?? method.DeclaredThisTier ?? ThisTier.None;
    }

    private Origin OfLocal(LocalVariable local, bool asStorage = false)
    {
        if(!IsOwnBinding(local))
        {
            if(InstanceIsOwn)
            {
                return Origin.Own;
            }

            if(capturesAreInputs)
            {
                return !local.IsRef && IsCopy(local, asStorage) && ReadableCapture(local) && !(asStorage && ElementsWritten(local)) ? Origin.Frozen : Origin.External;
            }

            return enclosing!.OfLocal(local, asStorage);
        }

        return local switch
        {
            { Ownership: OwnershipKind.Owned } => Origin.Own,
            { Parameter: { } parameter } when LendingConvention.ByLocation(parameter) => Origin.External,
            _ when local.Ownership == OwnershipKind.Unrestricted && ResultTransfers.Payloads(local.Type).Count > 0
                && ResultTransfers.Discipline(local.Type) != SubstructuralDiscipline.None => Origin.Own,
            { Ownership: OwnershipKind.Frozen } when survey.Assigned.Contains(local) => Origin.External,
            { Ownership: OwnershipKind.Frozen } => survey.Leased.TryGetValue(local, out var lender) ? Worst(Origin.Frozen, Of(lender)) : Origin.Frozen,
            { IsRef: true, Parameter: null } => RefOrigin(local, asStorage),
            { IsRef: true } => Origin.External,
            { Parameter.IsFlattened: true } when local.Type is not ITupleType && survey.Assigned.Contains(local) => Origin.External,
            { Parameter.IsFlattened: true } => local.Type is ITupleType ? Origin.Own : Origin.Frozen,
            _ when IsCopy(local, asStorage) => Origin.Own,
            _ when survey.Bindings.TryGetValue(local, out var source) && !survey.Assigned.Contains(local) && !survey.Aliased.Contains(local) =>
                source.Narrowed ? Origin.External : ThroughHops(Of(source.Scrutinee), source.Hops),
            _ when fresh.Contains(local) => Origin.Own,
            _ => Origin.External,
        };
    }

    public Origin OfReferent(Expression referent, bool asStorage = false)
    {
        var (byRef, isStatic, receiver) = OriginSurvey.Unwrapped(referent) switch
        {
            InvocationExpression { Signature: { } method } call => (method.Modifiers.IsRef, method.Modifiers.IsStatic, call.Method is null ? call.Receiver : Operands.ReceiverOf(call)),
            IndexExpression { Indexer: { } indexer } index => (indexer.Modifiers.IsRef, false, index.Receiver),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access => (property.Modifiers.IsRef, property.Modifiers.IsStatic, access.Receiver),
            PropertyReferenceExpression { Property: var property } => (property.Modifiers.IsRef, property.Modifiers.IsStatic, null),
            _ => (false, false, null),
        };

        if(!byRef)
        {
            return asStorage ? OfStorage(referent) : Of(referent);
        }

        if(isStatic || Kind is ScopeKind.Readonly)
        {
            return Origin.External;
        }

        return Worst(receiver is null ? This : Of(receiver), Lent(OriginSurvey.Unwrapped(referent)));
    }

    private Origin Lent(Expression call)
    {
        var (arguments, parameters) = call switch
        {
            InvocationExpression invocation => (invocation.Arguments, invocation.Parameters),
            IndexExpression index => ([index.Index], null),
            _ => ([], null),
        };

        var origin = Origin.Own;

        for(var i = 0; i < arguments.Count; i++)
        {
            if(!IsUnchangeable(arguments[i].Type) || (parameters is not null && i < parameters.Count && parameters[i].Modifier.IsRef))
            {
                origin = Worst(origin, Of(arguments[i]));
            }
        }

        return origin;
    }

    private static bool IsCopy(LocalVariable local, bool asStorage)
    {
        return (IsOwnCopy(local.Type) || (asStorage && HoldsElements(local.Type)))
            && !(LocalTiers.Current.Located(local) && LocalTiers.Current.IsLoan(local));
    }

    private static bool IsOwnCopy(IMistType type)
    {
        return ResultTransfers.Payloads(type).Count > 0 ? IsUnchangeable(type) : OwnedTypes.IsValue(type) && !IsView(type);
    }

    private static Origin ThroughHops(Origin origin, IReadOnlyList<Hop> hops)
    {
        foreach(var (field, holderType) in hops)
        {
            origin = Through(origin, field, holderType);
        }

        return origin;
    }
}