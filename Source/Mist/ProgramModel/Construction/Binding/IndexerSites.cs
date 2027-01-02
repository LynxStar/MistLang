using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class IndexerSite(ConstructedType? receiver) : IIndexerSite
{
    public IEqualityComparer<IMistType> IdentityComparer => ReferenceEqualityComparer.Instance;

    public IReadOnlyList<IConstructedType> EmptyPath => Array.Empty<ConstructedType>();

    public static IReadOnlyList<ConstructedType> Path(IReadOnlyList<IConstructedType> path)
    {
        return (IReadOnlyList<ConstructedType>)path;
    }

    public IReadOnlyList<IConstructedType> Append(IReadOnlyList<IConstructedType> path, IConstructedType construction)
    {
        ConstructedType[] extended = [.. Path(path), (ConstructedType)construction];
        return extended;
    }

    public IReadOnlyList<IIndexer> Declared(IMemberType member)
    {
        return ((MemberType)member).IndexersList;
    }

    public IIndexer? Projected(IMemberType member)
    {
        return ((MemberType)member).ProjectedRangeIndexer;
    }

    public IMistType Construction(IReadOnlyList<IConstructedType> path)
    {
        var reached = Path(path);
        return TypeSubstitution.ForPath(receiver, [.. reached.SkipLast(1)], interner: null).Apply(reached[^1], interner: null);
    }

    public bool SameContext(IMistType left, IMistType right)
    {
        return ContextKeys.Same(left, right);
    }

    public string? Signature(IIndexer indexer, IReadOnlyList<IConstructedType> path)
    {
        return OverloadSignature.Of((Indexer)indexer, Closing(path, interner: null), interner: null);
    }

    public IConditionalRead? Condition(IIndexer indexer, IReadOnlyList<IConstructedType> path)
    {
        return ((Indexer)indexer).ReadCondition is null ? null : ConditionalRead.Of((Indexer)indexer, Closing(path, interner: null));
    }

    public TypeSubstitution Closing(IReadOnlyList<IConstructedType> path, TypeInterner? interner)
    {
        return TypeSubstitution.ForPath(receiver, Path(path), interner);
    }
}

internal sealed class ConditionalRead(ClassType holder, IMistType argument) : IConditionalRead
{
    private readonly CloneDerivation clones = (holder.ProjectionSource ?? holder).ProjectionClones;

    public bool IsOwned => OwnedTypes.IsOwnedType(argument, clones);

    public bool IsCopiedSlot => ReferenceEquals(argument, holder.CopiedSlot);

    public bool CopiesOrAliases => OwnedTypes.ReadOf(argument, clones) == StoredRead.CopyOrAlias;

    public static ConditionalRead? Of(Indexer indexer, TypeSubstitution closing)
    {
        return indexer is { ReadCondition: { } slot, DeclaringType: ClassType holder }
            ? new ConditionalRead(holder, closing.Apply(slot, interner: null))
            : null;
    }
}

internal sealed class PositionSite(IMistType receiver, Scope? scope, IndexerSite reads, TypeInterner? interner) : IPositionSite, ICountSite
{
    private readonly (MistType? Owner, MistAssembly? Assembly) access = scope is null ? default : AccessSite.Of(scope);

    public bool IsReadable(IIndexer indexer)
    {
        return indexer is Indexer { Getter: { } getter } declared
            && Admits(getter, declared.Modifiers.Accessibility, declared.DeclaringType);
    }

    public IMistType ParameterType(ReachedIndexer reached)
    {
        return ConversionRelation.Unrefined(reads.Closing(reached.Path, interner).Apply(((Indexer)reached.Indexer).ParametersList[0].Type, interner));
    }

    public bool IsIndex(IMistType written)
    {
        return Indexability.IsIndex(written);
    }

    public bool IsInt(IMistType written)
    {
        return Indexability.IsInt(written);
    }

    public LookupResult Find(string name)
    {
        return TypeMemberLookup.Find((MistType)receiver, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
    }

    public bool IsReadable(PropertyResult found)
    {
        return found.Property is { Getter: { } getter } property
            && (scope is null || Admits(getter, property.Modifiers.Accessibility, found.DeclaringType as MistType));
    }

    private bool Admits(PropertyAccessor getter, Accessibility memberAccess, MistType? declaring)
    {
        return declaring is null || MemberAccess.Admits(access.Owner, access.Assembly,
            getter.Accessibility == Accessibility.Public ? memberAccess : getter.Accessibility, declaring, receiver);
    }
}

internal sealed class IndexerChoice(OverloadChoice<Indexer> choice, Expression? index, BuilderContext context) : IIndexerChoice
{
    public OverloadChoice<Indexer> Choice => choice;

    public IIndexer? Selected => choice.Selected;

    public bool IsAmbiguous => choice.Ambiguous.Count != 0;

    public bool TakesArgument => Indexability.Takes(choice, index!.Type, context);
}

internal sealed class IndexerOverloads(
    IMistType receiverType, IReadOnlyList<Expression> arguments, BuilderContext context, BindingContext? binding,
    IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths, IndexerSite reads, bool retypesArrays, bool readsEnums) : IIndexerOverloads
{
    private readonly ConstructedType? constructed = Indexability.Unwrapped(receiverType) as ConstructedType;
    private readonly TypeInterner interner = context.ProgramModel.TypeInterner;
    private readonly Expression? index = arguments.Count == 1 ? arguments[0] : null;
    private Dictionary<Indexer, IReadOnlyList<ConstructedType>>? closed;

    private IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? Reached => closed ?? paths;

    public bool IsProjected(IIndexer indexer)
    {
        return ((Indexer)indexer).ProjectedSlice is not null;
    }

    public IIndexer Close(ReachedIndexer reached)
    {
        var indexer = (Indexer)reached.Indexer;
        var copy = new Indexer(indexer.Type, [.. ValuePack.Expand(indexer.ParametersList, reads.Closing(reached.Path, interner), interner)], indexer.Modifiers)
        {
            ReadCondition = indexer.ReadCondition,
            Scope = indexer.Scope,
            DeclaringType = indexer.DeclaringType,
            DeclarationNode = indexer.DeclarationNode,
            Getter = indexer.Getter,
            Setter = indexer.Setter,
        };
        closed ??= new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(
            paths ?? new Dictionary<Indexer, IReadOnlyList<ConstructedType>>(), ReferenceEqualityComparer.Instance);
        closed[copy] = IndexerSite.Path(reached.Path);
        return copy;
    }

    public IReadOnlyList<IConstructedType> PathOf(IIndexer selected)
    {
        return Reached?.GetValueOrDefault((Indexer)selected) ?? [];
    }

    public IIndexerChoice Written(IReadOnlyList<IIndexer> candidates)
    {
        var declared = Entities(candidates);
        return Choice(binding is not null && arguments.Any(argument => TupleArgumentConversion.IsDeferred(argument)
            && argument is TupleLiteralExpression or UnboundLambdaExpression or UnboundContextualExpression)
            ? OverloadResolution.Select(declared, arguments, constructed, null, interner, null, Reached,
                new LambdaTrials(binding, context), new ContextualExpressionTrials(binding, context), context.Resolver.ConstructTask,
                sourceReceiver: receiverType, retypesArrays: retypesArrays, readsEnums: readsEnums)
            : OverloadResolution.Select(declared, arguments, constructed, null, interner, null, Reached, sourceReceiver: receiverType, retypesArrays: retypesArrays,
                readsEnums: readsEnums));
    }

    public IIndexerChoice Projected(IReadOnlyList<IIndexer> candidates)
    {
        return Choice(OverloadResolution.Select(Entities(candidates), arguments, constructed, null, interner, null, Reached, sourceReceiver: receiverType));
    }

    public IIndexerChoice Position(IReadOnlyList<IIndexer> candidates)
    {
        return Choice(OverloadResolution.Select(
            Entities(candidates), [Indexability.Position(index!.Node, context)], constructed, null, interner, null, Reached, sourceReceiver: receiverType));
    }

    private IndexerChoice Choice(OverloadChoice<Indexer> choice)
    {
        return new IndexerChoice(choice, index, context);
    }

    private static IReadOnlyList<Indexer> Entities(IReadOnlyList<IIndexer> candidates)
    {
        return candidates as IReadOnlyList<Indexer> ?? [.. candidates.Cast<Indexer>()];
    }
}