using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

        var reads = new IndexerSite(receiver as ConstructedType);
        var site = new PositionSite(receiver, scope, reads, interner);
        return IndexerSelection.Position(IndexerWalk.Reach(receiver, projected: false, reads), site) is { } position
            ? new OverloadChoice<Indexer> { Selected = (Indexer)position.Indexer, Substitution = reads.Closing(position.Path, interner) }
            : null;
    }

    /// <summary>
    /// The type an index is written against, as an argument is written against its parameter: the one every
    /// indexer that takes a single index gives it. An intrinsic indexer gives its parameter without the
    /// refinement, which is over the receiver's own length: the range proof judges that where the index meets
    /// the receiver, and a switch typed as the refinement would have each arm owe it instead.
    /// </summary>
    public static IMistType? SoleParameterType(IMistType receiverType, TypeInterner interner)
    {
        var receiver = Unwrapped(receiverType);
        var reads = new IndexerSite(receiver as ConstructedType);
        return IndexerSelection.SoleParameter(IndexerWalk.Reach(receiver, projected: false, reads), reached =>
        {
            var indexer = (Indexer)reached.Indexer;
            return Written(indexer, reads.Closing(reached.Path, interner).Apply(indexer.ParametersList[0].Type, interner));
        });
    }

    public static IMistType? WrittenAgainst(OverloadChoice<Indexer>? choice)
    {
        return choice is { Selected: { } selected, Form.Arguments: [var match] }
            ? Written(selected, match.Target)
            : null;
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
        return [.. IndexerWalk.Distinct(Reachable(receiverType, includeProjectedRange)).Cast<Indexer>()];
    }

    private static List<ReachedIndexer> Reachable(IMistType receiverType, bool includeProjectedRange)
    {
        var receiver = Unwrapped(receiverType);
        return IndexerWalk.Reach(receiver, includeProjectedRange, new IndexerSite(receiver as ConstructedType));
    }

    internal static bool Available(Indexer indexer, TypeSubstitution closing)
    {
        return IndexerWalk.Available(ConditionalRead.Of(indexer, closing));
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
        var index = arguments.Count == 1 ? arguments[0] : null;
        var reads = new IndexerSite(Unwrapped(receiverType) as ConstructedType);
        var overloads = new IndexerOverloads(receiverType, arguments, context, binding, paths, reads, retypesArrays, readsEnums);
        var selection = new IndexerSelection(indexers, index is not null && IsRange(index.Type), index is not null && IsIndex(index.Type), overloads);
        var decision = selection.Decide(IndexerWalk.Several(indexers, IndexerWalk.Reach(receiverType, projected: false, reads)));
        var choice = ((IndexerChoice)decision.Choice).Choice;
        if(decision is not { Declaration: Indexer declaration, Path: { } path })
        {
            return choice;
        }

        var form = choice.Form;
        if(form.Collection is not null && !ReferenceEquals(declaration, choice.Selected))
        {
            form = form with { Arguments = [.. form.Arguments.Select(match => match with { Declared = declaration.ParametersList[match.OriginalSlot] })] };
        }

        return new OverloadChoice<Indexer>(form)
        {
            Selected = declaration,
            Substitution = choice.Substitution,
            Path = IndexerSite.Path(path),
        };
    }

    public static IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? Paths(
        IMistType receiverType, bool includeProjectedRange)
    {
        var paths = new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

        foreach(var reached in IndexerWalk.Constructed(Reachable(receiverType, includeProjectedRange)))
        {
            paths.Add((Indexer)reached.Indexer, IndexerSite.Path(reached.Path));
        }

        return paths.Count == 0 ? null : paths;
    }

    public static PropertyResult? Count(IMistType receiverType, Scope? scope)
    {
        var receiver = Unwrapped(receiverType);
        return IndexerSelection.Count(new PositionSite(receiver, scope, new IndexerSite(receiver as ConstructedType), interner: null));
    }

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
        return IndexerWalk.Unwrapped(receiverType);
    }

    internal static bool IsInt(IMistType type)
    {
        return Unwrapped(type).FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName;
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