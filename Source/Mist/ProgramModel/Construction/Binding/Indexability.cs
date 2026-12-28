using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The ARGUMENT's type decides between reading one element and reading a sub-sequence, so an element
/// access cannot be typed from its receiver alone, and a list pattern needs both answers at once for its
/// positional elements and its slice.
/// </summary>
internal static class Indexability
{
    internal static bool RefusesElement(IMistType receiverType, IReadOnlyList<Indexer> indexers)
    {
        return MemberResolution.AnswersMembers(receiverType) && ArrayElement(receiverType) is null && indexers.Count == 0;
    }

    public static bool IsRange(IMistType type)
    {
        return type.FullyQualifiedName == WellKnownTypes.Range.FullyQualifiedName;
    }

    public static bool IsIndex(IMistType type)
    {
        return type.FullyQualifiedName == WellKnownTypes.Index.FullyQualifiedName;
    }

    public static IMistType? ArrayElement(IMistType type)
    {
        return type is ConstructedType constructed
            && constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            ? constructed.TypeArguments[0]
            : null
            ;
    }

    public static OverloadChoice<Indexer>? SelectPosition(IMistType receiverType, Scope scope, TypeInterner interner)
    {
        var receiver = Unwrapped(receiverType);
        if(ArrayElement(receiver) is not null)
        {
            return null;
        }

        var (owner, assembly) = AccessSite.Of(scope);
        OverloadChoice<Indexer>? intPosition = null;

        foreach(var (indexer, path) in Reachable(receiver, includeProjectedRange: false))
        {
            if(indexer is not { Modifiers.IsStatic: false, Getter: { } getter, ParametersList: [var parameter] }
                || !GetterIsAccessible(getter, indexer.Modifiers.Accessibility, indexer.DeclaringType, owner, assembly, receiver))
            {
                continue;
            }

            var closing = TypeSubstitution.ForPath(receiver as ConstructedType, path, interner);
            var type = ConversionRelation.Unrefined(closing.Apply(parameter.Type, interner));
            if(IsIndex(type))
            {
                return new OverloadChoice<Indexer> { Selected = indexer, Substitution = closing };
            }

            if(IsInt(type))
            {
                intPosition ??= new OverloadChoice<Indexer> { Selected = indexer, Substitution = closing };
            }
        }

        return intPosition;
    }

    private static bool GetterIsAccessible(
        PropertyAccessor getter, Accessibility memberAccess, MistType? declaring, MistType? owner, MistAssembly? assembly, IMistType receiver)
    {
        return declaring is null || MemberAccess.Admits(owner, assembly,
            getter.Accessibility == Accessibility.Public ? memberAccess : getter.Accessibility, declaring, receiver);
    }

    /// <summary>
    /// The type an index is written against, as an argument is written against its parameter: the one every
    /// indexer that takes a single index gives it. An intrinsic indexer gives its parameter without the
    /// refinement, which is over the receiver's own length: the range proof judges that where the index meets
    /// the receiver, and a switch typed as the refinement would have each arm owe it instead.
    /// </summary>
    public static IMistType? SoleParameterType(IMistType receiverType, TypeInterner interner)
    {
        IMistType? sole = null;

        foreach(var (_, type) in Written(receiverType, interner))
        {
            if(sole is not null && !ReferenceEquals(sole, type))
            {
                return null;
            }

            sole = type;
        }

        return sole;
    }

    public static IMistType? WrittenAgainst(OverloadChoice<Indexer>? choice)
    {
        return choice is { Selected: { } selected, Form.Arguments: [var match] }
            ? Written(selected, match.ConversionTarget)
            : null;
    }

    private static IEnumerable<(Indexer Indexer, IMistType Type)> Written(IMistType receiverType, TypeInterner interner)
    {
        var receiver = Unwrapped(receiverType);

        foreach(var (indexer, path) in Reachable(receiver, includeProjectedRange: false))
        {
            if(indexer.ParametersList is [var parameter])
            {
                yield return (indexer, Written(indexer, TypeSubstitution.ForPath(receiver as ConstructedType, path, interner).Apply(parameter.Type, interner)));
            }
        }
    }

    private static IMistType Written(Indexer indexer, IMistType closed)
    {
        return indexer.Modifiers.IsIntrinsic ? ConversionRelation.Unrefined(closed) : closed;
    }

    public static IMistType SliceType(IMistType receiverType, BuilderContext context)
    {
        var receiver = Unwrapped(receiverType);
        if(ArrayElement(receiver) is { } element)
        {
            return context.Resolver.ConstructArray(element, null);
        }

        if(receiver is ConstructedType { TypeArguments.Count: 2 } spanLike && SpanKind(spanLike.Definition) is { } kind)
        {
            return context.Resolver.ConstructLengthIndexed(kind, spanLike.TypeArguments[0], length: null);
        }

        return receiver.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName
            ? receiver
            : ErrorType.Instance
            ;
    }

    private static WellKnownType? SpanKind(IMistType definition)
    {
        return definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName ? WellKnownTypes.Span
            : definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName ? WellKnownTypes.ReadOnlySpan
            : null;
    }

    /// <summary>
    /// A call's candidates walk the inheritance chain through the scope tree; an index has no name to
    /// look up, so the walk is here.
    /// </summary>
    public static IReadOnlyList<Indexer> Indexers(IMistType receiverType, bool includeProjectedRange = false)
    {
        return [.. Reachable(receiverType, includeProjectedRange).Select(reached => reached.Indexer).Distinct()];
    }

    private static List<(Indexer Indexer, IReadOnlyList<ConstructedType> Path)> Reachable(
        IMistType receiverType, bool includeProjectedRange)
    {
        var found = new List<(Indexer Indexer, IReadOnlyList<ConstructedType> Path)>();
        var receiver = Unwrapped(receiverType);
        var seen = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var visited = new Dictionary<MemberType, List<IReadOnlyList<ConstructedType>>>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<(IMistType Type, IReadOnlyList<ConstructedType> Path, bool IncludeProjection)>();
        pending.Enqueue((receiver, [], includeProjectedRange));

        while(pending.Count > 0)
        {
            var (type, path, includeProjection) = pending.Dequeue();

            if(type is TypeParameter parameter && seen.Add(parameter))
            {
                foreach(var constraint in parameter.ConstraintsList.OfType<TypeConstraint>())
                {
                    pending.Enqueue((constraint.ConstraintType,
                        constraint.ConstraintType is ConstructedType bound ? [.. path, bound] : path, includeProjection));
                }

                continue;
            }

            if(((type as ConstructedType)?.Definition ?? type) is not MemberType member)
            {
                continue;
            }

            if(!visited.TryGetValue(member, out var earlier))
            {
                visited[member] = [path];
                found.AddRange(member.IndexersList.Select(indexer => (indexer, path)));

                if(includeProjection && member.ProjectedRangeIndexer is { } range)
                {
                    found.Add((range, path));
                }
            }
            else if(IsFurtherClosing(member, path, earlier, receiver))
            {
                earlier.Add(path);
                found.AddRange(member.IndexersList.Where(indexer => !found.Exists(other => ReferenceEquals(other.Indexer, indexer)
                    && Signature(indexer, other.Path, receiver) == Signature(indexer, path, receiver))).Select(indexer => (indexer, path)).ToList());
            }
            else
            {
                continue;
            }

            foreach(var inherited in Bases(member))
            {
                pending.Enqueue((inherited, inherited is ConstructedType constructed ? [.. path, constructed] : path, false));
            }
        }

        _ = found.RemoveAll(item => item.Indexer.ReadCondition is not null
            && !Available(item.Indexer, TypeSubstitution.ForPath(receiver as ConstructedType, item.Path, interner: null)));
        return found;
    }

    internal static bool Available(Indexer indexer, TypeSubstitution closing)
    {
        if(indexer is not { ReadCondition: { } slot, DeclaringType: ClassType holder })
        {
            return true;
        }

        var argument = closing.Apply(slot, interner: null);
        var clones = (holder.ProjectionSource ?? holder).ProjectionClones;
        return (OwnedTypes.IsOwnedType(argument, clones) || ReferenceEquals(argument, holder.CopiedSlot)) && OwnedTypes.ReadOf(argument, clones) == StoredRead.CopyOrAlias;
    }

    private static bool IsFurtherClosing(
        MemberType member, IReadOnlyList<ConstructedType> path, List<IReadOnlyList<ConstructedType>> earlier, IMistType receiver)
    {
        return member is AbstractType { TypeParametersList.Count: > 0 }
            && path.Count(step => ReferenceEquals(step.Definition, member)) == 1
            && earlier.TrueForAll(other => other.Count > 0 && !ContextKeys.Same(closing(other), closing(path)));

        IMistType closing(IReadOnlyList<ConstructedType> reached)
        {
            return TypeSubstitution.ForPath(receiver as ConstructedType, [.. reached.SkipLast(1)], interner: null).Apply(reached[^1], interner: null);
        }
    }

    private static string? Signature(Indexer indexer, IReadOnlyList<ConstructedType> path, IMistType receiver)
    {
        return OverloadSignature.Of(indexer, TypeSubstitution.ForPath(receiver as ConstructedType, path, interner: null), interner: null);
    }

    private static IEnumerable<IMistType> Bases(MemberType member)
    {
        if(member is ConcreteType { BaseType: { } baseType })
        {
            yield return baseType;
        }

        foreach(var abstractBase in member.BaseAbstractTypes.Where(abstractBase => TypeMemberLookup.Searches(member, abstractBase)))
        {
            yield return abstractBase;
        }
    }

    /// <summary>
    /// A from-end index that no indexer takes as it is reaches the element through a position instead,
    /// as C# lowers <c>c[^1]</c> onto Count and an int indexer.
    /// </summary>
    public static OverloadChoice<Indexer> Select(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Expression index, BuilderContext context, BindingContext? binding = null)
    {
        return Select(indexers, receiverType, index, context, binding, Paths(receiverType, IsRange(index.Type)));
    }

    public static OverloadChoice<Indexer> Select(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Expression index, BuilderContext context, BindingContext? binding,
        IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths, bool retypesArrays = false, bool readsEnums = false)
    {
        return Select(indexers, receiverType, [index], context, binding, paths, retypesArrays, readsEnums);
    }

    public static OverloadChoice<Indexer> Select(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, IReadOnlyList<Expression> arguments, BuilderContext context, BindingContext? binding,
        IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths, bool retypesArrays, bool readsEnums)
    {
        var closings = SeveralClosings(indexers, receiverType, context.ProgramModel.TypeInterner);
        if(closings.Count == 0)
        {
            return SelectAmong(indexers, receiverType, arguments, context, binding, paths, retypesArrays, readsEnums);
        }

        var reached = new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(paths ?? new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(), ReferenceEqualityComparer.Instance);
        closings.ForEach(each => reached[each.Closed] = each.Path);

        var single = indexers.Where(indexer => !closings.Exists(each => ReferenceEquals(each.Declared, indexer)));
        var choice = SelectAmong([.. single, .. closings.Select(each => each.Closed)], receiverType, arguments, context, binding, reached, retypesArrays, readsEnums);
        if(choice.Selected is not { } selected)
        {
            return choice;
        }

        var declaration = closings.Find(each => ReferenceEquals(each.Closed, selected)).Declared ?? selected;
        var form = choice.Form;
        if(form.Collection is not null && !ReferenceEquals(declaration, selected))
        {
            form = form with { Arguments = [.. form.Arguments.Select(match => match with { Declared = declaration.ParametersList[match.OriginalSlot] })] };
        }

        return new OverloadChoice<Indexer>(form)
        {
            Selected = declaration,
            Substitution = choice.Substitution,
            Path = reached.GetValueOrDefault(selected) ?? [],
        };
    }

    /// <summary>
    /// An indexer the receiver reaches at several closings is a candidate at each, as a copy with that closing's parameter
    /// types, so that a tie names them apart.
    /// </summary>
    private static List<(Indexer Declared, Indexer Closed, IReadOnlyList<ConstructedType> Path)> SeveralClosings(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, TypeInterner interner)
    {
        var receiver = Unwrapped(receiverType) as ConstructedType;
        return [.. Reachable(receiverType, includeProjectedRange: false).GroupBy(reached => reached.Indexer)
            .Where(group => group.Skip(1).Any() && indexers.Contains(group.Key)).SelectMany(group => group)
            .Select(reached => (reached.Indexer, Closed(reached.Indexer, TypeSubstitution.ForPath(receiver, reached.Path, interner), interner), reached.Path))];
    }

    private static Indexer Closed(Indexer indexer, TypeSubstitution closing, TypeInterner interner)
    {
        return new Indexer(indexer.Type, [.. ValuePack.Expand(indexer.ParametersList, closing, interner)], indexer.Modifiers)
        {
            ReadCondition = indexer.ReadCondition,
            Scope = indexer.Scope,
            DeclaringType = indexer.DeclaringType,
            DeclarationNode = indexer.DeclarationNode,
            Getter = indexer.Getter,
            Setter = indexer.Setter,
        };
    }

    private static OverloadChoice<Indexer> SelectAmong(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, IReadOnlyList<Expression> arguments, BuilderContext context, BindingContext? binding,
        IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths, bool retypesArrays, bool readsEnums)
    {
        var index = arguments.Count == 1 ? arguments[0] : null;
        var isRange = index is not null && IsRange(index.Type);
        var constructed = Unwrapped(receiverType) as ConstructedType;
        var interner = context.ProgramModel.TypeInterner;
        var declared = isRange ? indexers.Where(candidate => candidate.ProjectedSlice is null).ToList() : indexers;
        var choice = binding is not null && arguments.Any(argument => TupleArgumentConversion.IsDeferred(argument)
            && argument is TupleLiteralExpression or UnboundLambdaExpression or UnboundContextualExpression)
            ? OverloadResolution.Select(declared, arguments, constructed, null, interner, null, paths,
                new LambdaTrials(binding, context), new ContextualExpressionTrials(binding, context), context.Resolver.ConstructTask,
                sourceReceiver: receiverType, retypesArrays: retypesArrays, readsEnums: readsEnums)
            : OverloadResolution.Select(declared, arguments, constructed, null, interner, null, paths, sourceReceiver: receiverType, retypesArrays: retypesArrays,
                readsEnums: readsEnums);

        if(isRange && choice.Ambiguous.Count == 0 && !Takes(choice, index!.Type, context))
        {
            var projected = indexers.Where(candidate => candidate.ProjectedSlice is not null).ToList();
            if(projected.Count > 0)
            {
                return OverloadResolution.Select(projected, arguments, constructed, null, interner, null, paths, sourceReceiver: receiverType);
            }
        }

        return choice.Selected is null && index is not null && IsIndex(index.Type)
            ? OverloadResolution.Select(declared, [Position(index.Node, context)], constructed, null, interner, null, paths, sourceReceiver: receiverType)
            : choice
            ;
    }

    public static IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? Paths(
        IMistType receiverType, bool includeProjectedRange)
    {
        var paths = new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

        foreach(var (indexer, path) in Reachable(receiverType, includeProjectedRange).Where(reached => reached.Path.Count > 0))
        {
            _ = paths.TryAdd(indexer, path);
        }

        return paths.Count == 0 ? null : paths;
    }

    public static PropertyResult? Count(IMistType receiverType, Scope? scope)
    {
        var receiver = Unwrapped(receiverType);
        var (owner, assembly) = scope is null ? default : AccessSite.Of(scope);
        foreach(var name in CountNames)
        {
            if(TypeMemberLookup.Find(receiver, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null))
                    is PropertyResult { Property: { Getter: { } getter } property } result
                && IsInt(property.Type)
                && (scope is null || GetterIsAccessible(getter, property.Modifiers.Accessibility, result.DeclaringType as MistType, owner, assembly, receiver)))
            {
                return result;
            }
        }

        return null;
    }

    private static readonly string[] CountNames = ["Length", "Count"];

    public static void RecordCount(PropertyResult? count, IMistType receiverType, Storm.Runtime.SyntaxNode node, Scope scope, BuilderContext context)
    {
        if(count is not null)
        {
            var closing = TypeSubstitution.ForMember(Unwrapped(receiverType) as ConstructedType, count, context.ProgramModel.TypeInterner, receiverType);
            context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(count, closing, node, scope);
        }
    }

    public static (IMistType Type, CountedSlice Read)? CountedSliceOf(IMistType receiverType, Property count, Storm.Runtime.SyntaxNode node, Scope scope, BuilderContext context)
    {
        var range = new DefaultExpression(node, context.Resolver.LookupWellKnown(WellKnownTypes.Range));

        var candidates = Indexers(receiverType, includeProjectedRange: true);

        if(Select(candidates, receiverType, range, context) is not { Selected: { Modifiers.IsIntrinsic: false } indexer } choice
            || !Takes(choice, range.Type, context))
        {
            return null;
        }

        var projected = BindSelectedIndexer(indexer, choice.Substitution, node, scope, context, recordCount: false);
        return (IndexerType(indexer, choice.Substitution, context), projected ?? new CountedSlice(count, indexer, null));
    }

    public static CountedSlice? BindSelectedIndexer(
        Indexer indexer, TypeSubstitution closing, Storm.Runtime.SyntaxNode node, Scope scope, BuilderContext context, bool recordCount)
    {
        var registry = context.ProgramModel.ConstructorConstraintClosures;
        if(indexer.ProjectedSlice is not { Method: { } method } projected)
        {
            registry.RecordMember(indexer.Scope, closing, node, scope);
            return indexer.ProjectedSlice;
        }

        var interner = context.ProgramModel.TypeInterner;
        if(recordCount && projected.CountLookup is { } count)
        {
            registry.RecordStorageMember(count, closing.ThroughPath(count.BaseConstructions, interner), node, scope);
        }

        var sliceClosing = closing.ThroughPath(projected.MethodPath, interner);
        registry.RecordMember(method.Scope, sliceClosing, node, scope);
        return method.ContextBindingsList.Count == 0 ? projected
            : projected with { ContextTypes = ContextBinding.TypesOf(method, type => sliceClosing.Apply(type, interner)) };
    }

    public static bool Takes(OverloadChoice<Indexer>? choice, IMistType argumentType, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;

        if(WrittenAgainst(choice) is not { } target)
        {
            return false;
        }

        var slot = ConversionRelation.Unrefined(target);

        return (IsInt(argumentType) && IsIndex(slot))
            || ConversionClassifier.Classify(argumentType, slot, interner) is not (ConversionKind.None or ConversionKind.Explicit);
    }

    internal static IMistType Unwrapped(IMistType receiverType)
    {
        return receiverType switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            RefinedType refined => Unwrapped(refined.BaseType),
            _ => receiverType,
        };
    }

    private static bool IsInt(IMistType type)
    {
        return type switch
        {
            RefinedType refined => IsInt(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsInt(aliased),
            _ => type.FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName,
        };
    }

    public static Expression Position(Storm.Runtime.SyntaxNode node, BuilderContext context)
    {
        return new DefaultExpression(node, context.Resolver.LookupWellKnown(WellKnownTypes.Int32));
    }

    public static IMistType IndexerType(Indexer indexer, TypeSubstitution substitution, BuilderContext context)
    {
        return ClrInboundLifting.Close(
            indexer.Modifiers,
            substitution.Apply(indexer.Type, context.ProgramModel.TypeInterner),
            context.Resolver.LookupWellKnown(WellKnownTypes.Void),
            context.ProgramModel.TypeInterner);
    }
}