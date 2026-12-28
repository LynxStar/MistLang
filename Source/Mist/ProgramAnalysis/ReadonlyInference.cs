using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Readonly-contexts Requirements 10.4, 10.7 and 11 privilege auto-getters and constructor
/// field writes. Purity Requirement 11 also admits writes and local calls on owned receivers,
/// subject to <see cref="PurityJudge"/>'s owned-store constraint; external storage writes
/// still count (purity Requirement 4.1).
/// During signature publication the caller uses the current callee promises. Standalone
/// inference solves readonly dependencies that have no supplied promise oracle.
/// Memoize all reached members only on success; on failure memoize the root alone, since
/// other members reached on that path can still be readonly.
/// </summary>
internal sealed partial class ReadonlyInference(FlowGraphs flowGraphs,
    Func<object, Promise>? inferred = null, FormattingCallbacks? callbacks = null, CloneDerivation? clones = null,
    Func<object, bool>? keepsReceiver = null, Func<object, bool>? readonlyConstructor = null, ConstructorSignatures? constructors = null)
{
    private readonly Dictionary<object, bool> settled = new(ReferenceEqualityComparer.Instance);
    private readonly FormattingCallbacks formatting = callbacks ?? new();
    private readonly CloneDerivation cloneDerivation = clones ?? flowGraphs.Clones;
    private readonly ConstructorSignatures publishedConstructors = constructors ?? flowGraphs.Constructors;

    private bool KeepsReceiver(object constructor)
    {
        return keepsReceiver is not null ? keepsReceiver(constructor) : publishedConstructors.KeepsReceiver(constructor);
    }

    private bool ConstructorIsReadonly(object constructor)
    {
        return readonlyConstructor is not null ? readonlyConstructor(constructor) : publishedConstructors.IsReadonly(constructor);
    }

    public bool IsReadonly(Method method)
    {
        method = method.SourceDeclaration ?? method;
        return method.Modifiers.IsReadonly || (method.Body is not null && Settle(method));
    }

    public bool IsReadonly(ConcreteType type)
    {
        return type.Modifiers.IsReadonly || Settle(type);
    }

    public bool IsReadonly(TypeInitializer initializer)
    {
        return Settle(initializer);
    }

    public bool IsReadonlyGetter(Property property)
    {
        return IsReadonlyAccessor(property.Getter, property.Modifiers, property.DeclaringType);
    }

    public bool IsReadonlyGetter(Indexer indexer)
    {
        return IsReadonlyAccessor(indexer.Getter, indexer.Modifiers, indexer.DeclaringType);
    }

    public bool IsReadonlySetter(PropertyAccessor setter)
    {
        return !setter.IsAuto && Settle(setter);
    }

    public bool IsReadonly(LambdaExpression lambda)
    {
        return Settle(lambda);
    }

    public static MemberModifiers Declared(PropertyAccessor? accessor, MemberModifiers owner)
    {
        return accessor?.OwnModifiers ?? owner;
    }

    private bool IsLocalMember(object member, MemberModifiers declared, MemberType? owner = null)
    {
        return inferred is { } oracle ? oracle(member).Local
            : ProjectionLocality.Declared(declared, owner ?? (member as Method)?.DeclaringType).IsLocal || member is PropertyAccessor { IsAuto: true };
    }

    private bool BodilessReadonly(object member, MemberModifiers declared)
    {
        return declared.IsReadonly || inferred?.Invoke(member).Readonly == true;
    }

    private bool IsReadonlyAccessor(PropertyAccessor? accessor, MemberModifiers owner, MemberType? declaringType)
    {
        if(accessor is null)
        {
            return false;
        }

        var declared = Declared(accessor, owner);

        if(declaringType is AbstractType)
        {
            return BodilessReadonly(accessor, declared);
        }

        return declared.IsReadonly || accessor.IsAuto || Settle(accessor);
    }

    private bool Settle(object root)
    {
        if(settled.TryGetValue(root, out var known))
        {
            return known;
        }

        var reached = new List<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(root);

        while(pending.Count > 0)
        {
            var member = pending.Pop();

            if(!seen.Add(member))
            {
                continue;
            }

            if(settled.TryGetValue(member, out var before))
            {
                if(before)
                {
                    continue;
                }

                settled[root] = false;
                return false;
            }

            var callees = new List<object>();

            if(Writes(member, callees))
            {
                settled[root] = false;
                return false;
            }

            reached.Add(member);

            foreach(var callee in callees)
            {
                pending.Push(callee);
            }
        }

        foreach(var member in reached)
        {
            settled[member] = true;
        }

        return true;
    }

    private bool Writes(object member, List<object> callees)
    {
        foreach(var root in Roots(member))
        {
            var origins = new Origins(flowGraphs, root, member, ScopeKind.Readonly, keepsReceiver: KeepsReceiver);

            var visited = BodyWalker.DescendantsAndSelf(root, (Parent: (object?)null, Current: (object?)null, Deferred: false),
                static (node, previous) => (previous.Current, node, previous.Deferred || node is LambdaExpression or LocalFunctionStatement));
            foreach(var (node, position) in visited)
            {
                var readsTarget = position.Parent is not AssignmentExpression assignment
                    || !ReferenceEquals(node, assignment.Target)
                    || AnalysisContext.AssignmentDirection(assignment).HasFlag(AccessDirection.Read);
                if(Writes(node, readsTarget, origins, member, callees)
                    || (!position.Deferred && node is AsyncBlockExpression block && ExitWrites(block.Body, member, callees)))
                {
                    return true;
                }
            }

            if(ExitWrites(member is LambdaExpression ? member : root, member, callees))
            {
                return true;
            }
        }

        return PurityJudge.ChainedOf(member) is { } chained && !ConstructorIsReadonly(chained);
    }

    private bool ExitWrites(object scope, object member, List<object> callees)
    {
        return PurityJudge.ExitDropEffects(flowGraphs, scope, member)
            .Any(exit => !IsLocalMember(exit.Drop, exit.Drop.Modifiers) && Unproven(exit.Drop, callees));
    }

    private bool Writes(object node, bool readsTarget, Origins origins, object member, List<object> callees)
    {
        return Triggers(node, member, callees) || node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Any(pair => Writes(pair.Target, origins, member) || StoresUnowned(origins, pair.Target, pair.Value, cloneDerivation)),
            SwapExpression or ReplaceExpression => Exchanges.Stores(node).Any(pair => Writes(pair.Target, origins, member) || StoresUnowned(origins, pair.Target, pair.Value, cloneDerivation)),
            CompoundAssignmentExpression compound => Writes(compound.Target, origins, member)
                || (compound.Operator is { Modifiers.IsIntrinsic: false } compoundOperator && Unproven(compoundOperator, callees)),
            ObjectInitializerAssignment { IsTargetFailed: false } entry => StoresUnowned(origins, entry, cloneDerivation) || EntryWrites(entry, callees),
            IndexExpression { Indexer: { } indexer } indexed =>
                CountWrites(indexed.FromEnd, origins.Of(indexed.Receiver), callees)
                || (readsTarget && !OwnLocalCallee(indexer.Getter, indexer.Modifiers, origins.Of(indexed.Receiver), indexer.DeclaringType)
                    && UnprovenGetter(indexer.Getter, indexer.Modifiers, indexer.DeclaringType, callees)),
            IndexExpression { FromEnd: { } counted } indexed => CountWrites(counted, origins.Of(indexed.Receiver), callees),
            IndexExpression { Slice: { } slice } sliced => SliceWrites(slice, origins.Of(sliced.Receiver), callees),
            ListPattern list => PatternCalls.Of(list).Any(accessor => accessor switch
            {
                Property count => UnprovenGetter(count.Getter, count.Modifiers, count.DeclaringType, callees),
                Indexer indexer => UnprovenGetter(indexer.Getter, indexer.Modifiers, indexer.DeclaringType, callees),
                Method slice => Unproven(slice, callees),
                _ => false,
            }),
            // An intrinsic operator is the target's own arithmetic, with no body that could write.
            BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } binaryOperator } => Unproven(binaryOperator, callees),
            UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } unaryOperator } => Unproven(unaryOperator, callees),
            CastExpression { Operator: { Modifiers.IsIntrinsic: false } conversion } => Unproven(conversion, callees),
            ImplicitConversionExpression { Operator: { Modifiers.IsIntrinsic: false } conversion } => Unproven(conversion, callees),
            CloneExpression clone => CloneWrites(clone, origins, callees),
            InvocationExpression { Method: null } call => CallsFunctionValue(call, origins, callees),
            InvocationExpression { Method: { } method } when TaskResult.IsDrop(method) => false,
            InvocationExpression invocation => (!OwnLocalCallee(invocation, origins) && Unproven(invocation.Method, callees))
                || ComparesWriting(ElementComparisons.Of(invocation, out _), callees),
            BinaryExpression { Operator: null } comparison => ComparesWriting(ElementComparisons.OfAnonymous(comparison), callees),
            DefaultExpression fallback when PurityJudge.DefaultsTypeParameter(fallback) => true,
            NewExpression allocation => PurityJudge.ConstructorOf(allocation) is { } constructor
                ? !ConstructorIsReadonly(constructor)
                : PurityJudge.AllocatesTypeParameter(allocation),
            PropertyReferenceExpression { Property: { } read } when readsTarget => UnprovenGetter(read.Getter, read.Modifiers, read.DeclaringType, callees),
            MemberAccessExpression { Member: PropertyResult { Property: { } accessed } } access when readsTarget =>
                !OwnLocalCallee(accessed.Getter, accessed.Modifiers, HolderOf(origins, access), accessed.DeclaringType)
                && UnprovenGetter(accessed.Getter, accessed.Modifiers, accessed.DeclaringType, callees),
            ExtensionPropertyAccessExpression { Property: { } extended } extension when readsTarget =>
                !OwnLocalCallee(extended.Getter, extended.Modifiers, origins.Of(extension.Receiver), extended.DeclaringType)
                && UnprovenGetter(extended.Getter, extended.Modifiers, extended.DeclaringType, callees),
            PropertySubpattern subpattern when PatternCalls.GetterOf(subpattern) is { } tested =>
                UnprovenGetter(tested.Getter, tested.Modifiers, tested.DeclaringType, callees),
            ForEachStatement loop => LoopWrites(loop, origins, callees),
            _ => false,
        };
    }

    private bool Writes(Expression target, Origins origins, object member)
    {
        return target switch
        {
            _ when Target(target) is { } written => !Privileged(member, target, written) && HolderOf(origins, target) is not Origin.Own,
            SpreadExpression { Operand: var pack } => !(Builds(member) && StoresInThis(pack)) && Writes(pack, origins, member),
            ThisExpression => member is not (Constructor or ConcreteType) && origins.This is not Origin.Own,
            LocalReferenceExpression { Local.IsRef: true } => origins.OfStorage(target) is not Origin.Own,
            InvocationExpression { Signature.Modifiers.IsRef: true } => origins.OfReferent(target) is not Origin.Own,
            IndexExpression { Indexer: { } indexer } => HolderOf(origins, target) is not Origin.Own || !LocalSetter(indexer.Setter, indexer.Modifiers, indexer.DeclaringType),
            IndexExpression => HolderOf(origins, target) is not Origin.Own,
            PropertyReferenceExpression property when Builds(member) && AutoStorage(property.Property) => false,
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult property } when Builds(member) && AutoStorage(property.Property) => false,
            BackingFieldReferenceExpression or PropertyReferenceExpression => true,
            MemberAccessExpression { Member: PropertyResult { Property: var set } } => HolderOf(origins, target) is not Origin.Own || !LocalSetter(set.Setter, set.Modifiers, set.DeclaringType),
            ExtensionPropertyAccessExpression { Property: var extended } => HolderOf(origins, target) is not Origin.Own || !LocalSetter(extended.Setter, extended.Modifiers, extended.DeclaringType),
            _ => false,
        };
    }

    private bool ComparesWriting(IReadOnlyList<Method>? compared, List<object> callees)
    {
        return compared is not null && compared.Any(callee => Unproven(callee, callees));
    }

    private bool CountWrites(CountedIndexer? counted, Origin holder, List<object> callees)
    {
        return counted is { Count: var count }
            && !OwnLocalCallee(count.Getter, count.Modifiers, holder, count.DeclaringType)
            && UnprovenGetter(count.Getter, count.Modifiers, count.DeclaringType, callees);
    }

    private bool SliceWrites(CountedSlice? slice, Origin holder, List<object> callees)
    {
        if(slice is null)
        {
            return false;
        }

        var count = slice.Count;

        return (!OwnLocalCallee(count.Getter, count.Modifiers, holder, count.DeclaringType) && UnprovenGetter(count.Getter, count.Modifiers, count.DeclaringType, callees))
            || (slice.Indexer is { } indexer
                && !OwnLocalCallee(indexer.Getter, indexer.Modifiers, holder, indexer.DeclaringType)
                && UnprovenGetter(indexer.Getter, indexer.Modifiers, indexer.DeclaringType, callees))
            || (slice.Method is { } method
                && !(!method.Modifiers.IsStatic && holder is Origin.Own && IsLocalMember(method, method.Modifiers))
                && Unproven(method, callees));
    }

    private bool EntryWrites(ObjectInitializerAssignment entry, List<object> callees)
    {
        if(entry.Add is { } add)
        {
            return !IsLocalMember(add, add.Modifiers) && Unproven(add, callees);
        }

        return entry.Member is PropertyResult { Property: { Setter: { } setter } property }
            && !LocalSetter(setter, property.Modifiers, property.DeclaringType)
            && UnprovenSetter(setter, property.Modifiers, callees);
    }

    private bool CloneWrites(CloneExpression clone, Origins origins, List<object> callees)
    {
        bool writes(Method method)
        {
            return !(origins.Of(clone.Source) is Origin.Own && IsLocalMember(method, method.Modifiers))
                && Unproven(method, callees);
        }

        return clone.CopiesOwnedFields
            ? CloneCalls.ForOwnedFields(flowGraphs, clone, cloneDerivation).Any(call => call.Method is not { } fieldClone || writes(fieldClone))
            : PurityJudge.CloneOf(clone.Type) is { } method && writes(method);
    }

    private bool LoopWrites(ForEachStatement loop, Origins origins, List<object> callees)
    {
        var holder = origins.Of(loop.Collection);

        if(ClrCallbacks.IsUnrecorded(loop))
        {
            return true;
        }

        foreach(var method in LoopEnumerators.CallsReachingPastTheEnumerator(loop))
        {
            if(!(holder is Origin.Own && IsLocalMember(method, method.Modifiers)) && Unproven(method, callees))
            {
                return true;
            }
        }

        return LoopEnumerators.CurrentReachingPastTheEnumerator(loop) is { } current
            && !OwnLocalCallee(current.Getter, current.Modifiers, holder, current.DeclaringType)
            && UnprovenGetter(current.Getter, current.Modifiers, current.DeclaringType, callees);
    }

    public static bool StoresUnowned(Origins origins, Expression target, Expression value, CloneDerivation clones)
    {
        var owned = target switch
        {
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => OwnedSlots.IsOwned(target, clones),
            LocalReferenceExpression { Local.IsRef: true } local => origins.ReferentsOf(local.Local).Any(origins.IsOwnedSlot),
            InvocationExpression { Signature.Modifiers.IsRef: true } => true,
            _ => false,
        };

        return owned && HolderOf(origins, target) is Origin.Own && Unowned(origins, value);
    }

    public static bool StoresUnowned(Origins origins, ObjectInitializerAssignment entry, CloneDerivation clones)
    {
        return entry.Member is FieldResult { Field: var field } && OwnedSlots.IsOwned(field, field.DeclaringType, clones)
            && Unowned(origins, entry.Value);
    }

    private static bool Unowned(Origins origins, Expression value)
    {
        return !Origins.IsUnchangeable(value.Type) && origins.Of(value) is not Origin.Own;
    }

    private bool OwnLocalCallee(InvocationExpression invocation, Origins origins)
    {
        return invocation.Method is { Modifiers: { IsStatic: false } modifiers } callee
            && (Operands.ReceiverOf(invocation) is { } receiver and not ThisExpression ? origins.Of(receiver) is Origin.Own : Builds(origins.Member) || origins.This is Origin.Own)
            && IsLocalMember(callee, modifiers);
    }

    private bool OwnLocalCallee(PropertyAccessor? getter, MemberModifiers owner, Origin holder, MemberType? declaring)
    {
        return getter is not null && !owner.IsStatic && holder is Origin.Own && IsLocalMember(getter, Declared(getter, owner), declaring);
    }

    private bool LocalSetter(PropertyAccessor? setter, MemberModifiers owner, MemberType? declaring)
    {
        return setter is not null && IsLocalMember(setter, Declared(setter, owner), declaring);
    }

    public static Origin HolderOf(Origins origins, Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: true } or PropertyResult { Property.Modifiers.IsStatic: true } } => Origin.External,
            MemberAccessExpression { Member: FieldResult } access => origins.OfStorage(access.Receiver),
            MemberAccessExpression access => origins.Of(access.Receiver),
            ExtensionPropertyAccessExpression extension => origins.Of(extension.Receiver),
            IndexExpression index => origins.Of(index.Receiver),
            LocalReferenceExpression local => origins.OfStorage(local),
            InvocationExpression call => origins.OfReferent(call),
            _ => origins.This,
        };
    }

    /// <summary>
    /// The constructing expression owns the instance under construction (purity Requirement 6.1), so its constructor may
    /// store into any pack that instance holds, an inherited one included, and call any <c>local</c> member of it.
    /// </summary>
    private static bool Builds(object? member)
    {
        return member is ConcreteType or Constructor { Modifiers.IsStatic: false };
    }

    private static bool StoresInThis(Expression pack)
    {
        return pack switch
        {
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false } => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false }, Receiver: var receiver } =>
                receiver is ThisExpression || (OwnedTypes.IsValue(receiver.Type) && StoresInThis(receiver)),
            _ => false,
        };
    }

    private static bool AutoStorage(Property property)
    {
        return property is
        {
            Modifiers: { IsStatic: false, IsRef: false, IsClrProjected: false, IsIntrinsic: false },
            Getter.IsAuto: true,
            Setter: null or { IsAuto: true },
        };
    }

    private static bool Privileged(object member, Expression target, Field written)
    {
        var (built, statics) = member switch
        {
            Constructor constructor => (constructor.DeclaringType, constructor.Modifiers.IsStatic),
            ConcreteType type => (type, false),
            TypeInitializer { Type: var initialized } => (initialized, true),
            _ => (null, false),
        };

        return built is not null && written.Modifiers.IsStatic == statics
            && (statics ? ReferenceEquals(written.DeclaringType, built)
                : target is FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression }
                    && (!written.Modifiers.IsRef || ReferenceEquals(written.DeclaringType, built)));
    }

    private bool Unproven(Method? callee, List<object> callees)
    {
        if(callee is null)
        {
            return true;
        }

        callee = callee.SourceDeclaration ?? callee;

        if(callee.Modifiers.IsReadonly || callee is CastOperator { CopiesClone: true })
        {
            return false;
        }

        if(callee.Body is null || callee is { DeclaringType: AbstractType, Modifiers.IsStatic: false })
        {
            return !BodilessReadonly(callee, callee.Modifiers);
        }

        return UnprovenDependency(callee, callees);
    }

    private bool UnprovenGetter(PropertyAccessor? getter, MemberModifiers owner, MemberType? declaringType, List<object> callees)
    {
        var declared = Declared(getter, owner);

        if(declared.IsReadonly)
        {
            return false;
        }

        if(getter is null)
        {
            return true;
        }

        if(declaringType is AbstractType || (!getter.IsAuto && getter.Body is null && getter.ExpressionBody is null))
        {
            return !BodilessReadonly(getter, declared);
        }

        if(getter.IsAuto)
        {
            return false;
        }

        return UnprovenDependency(getter, callees);
    }

    private bool UnprovenSetter(PropertyAccessor setter, MemberModifiers owner, List<object> callees)
    {
        var declared = Declared(setter, owner);

        if(declared.IsReadonly)
        {
            return false;
        }

        if(setter.IsAuto || (setter.Body is null && setter.ExpressionBody is null))
        {
            return !BodilessReadonly(setter, declared);
        }

        return UnprovenDependency(setter, callees);
    }

    private bool UnprovenDependency(object callee, List<object> callees)
    {
        if(inferred is { } signature)
        {
            return !signature(callee).Readonly;
        }

        callees.Add(callee);
        return false;
    }

    internal static IEnumerable<object> Roots(object member)
    {
        switch(member)
        {
            case Method { Body: { } body }:
                yield return body;

                if(member is Constructor constructor)
                {
                    foreach(var argument in constructor.ChainArgumentsList)
                    {
                        yield return argument;
                    }

                    foreach(var initializer in PurityInference.InstanceInitializers(constructor))
                    {
                        yield return initializer;
                    }
                }

                break;

            case ConcreteType type:
                foreach(var initializer in PurityInference.ImplicitConstructorInitializers(type))
                {
                    yield return initializer;
                }

                break;

            case TypeInitializer initializer:
                foreach(var root in initializer.Initializers())
                {
                    yield return root;
                }

                break;

            case PropertyAccessor accessor:
                if(accessor.Body is { } accessorBody)
                {
                    yield return accessorBody;
                }

                if(accessor.ExpressionBody is { } expression)
                {
                    yield return expression;
                }

                break;

            case LambdaExpression lambda:
                if(((object?)lambda.Body ?? lambda.Result) is { } lambdaBody)
                {
                    yield return lambdaBody;
                }

                break;
        }
    }

    public static string? IndexedWriteTargetName(IndexExpression index)
    {
        return Rooted(index.Receiver);
    }

    private static string? Rooted(Expression receiver)
    {
        return receiver switch
        {
            FieldReferenceExpression field => field.Field.Name,
            MemberAccessExpression { Member: FieldResult found } => found.Field.Name,
            MemberAccessExpression access => Rooted(access.Receiver),
            ExtensionPropertyAccessExpression extension => Rooted(extension.Receiver),
            IndexExpression nested => Rooted(nested.Receiver),
            ThisExpression => "this",
            _ => null,
        };
    }

    private static Field? Target(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression field => field.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        };
    }
}