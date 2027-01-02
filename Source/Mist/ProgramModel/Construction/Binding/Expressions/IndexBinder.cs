using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class IndexBinder(IndexSuffixPostfixSuffixNode node, Expression receiver, BindingContext ctx, BuilderContext context) : IIndexSuffixSteps
{
    internal static Expression Bind(
        IndexSuffixPostfixSuffixNode node, Expression receiver, BindingContext ctx, BuilderContext context)
    {
        return (Expression)IndexSuffixBinding.Bind(node, new IndexBinder(node, receiver, ctx, context));
    }

    private BindingAttempt<(IFailureValue Result, bool Wanted)> first = null!;
    private IReadOnlyList<Indexer> candidates = [];
    private IReadOnlyList<Indexer> reachable = [];
    private IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths;
    private IndexTarget.Tried? tried;
    private ArgumentListNode? written;
    private IReadOnlyList<Expression> arguments = [];
    private IReadOnlyList<EmptySpread> empty = [];
    private OverloadChoice<Indexer> choice = null!;
    private Diagnostic? pending;
    private ConstructedType? owned;
    private IReadOnlyList<SlotCapture> slots = [];
    private IReadOnlyList<SlotCapture> captures = [];
    private OverloadChoice<Indexer> through = null!;
    private CountedSlice? slice;
    private CountedIndexer? fromEnd;

    private TypeInterner Interner => context.ProgramModel.TypeInterner;
    private Indexer Selected => choice.Selected!;
    private Expression Index => arguments[0];

    public IFailureValue Receiver => receiver;
    public IMistType Error => ErrorType.Instance;
    public IEnumType? Flags => FlagsBinder.Indexed(receiver, context);
    public bool Withheld => ctx.Enums.IsWithheld;
    public bool Wanted => first.Bound.Wanted;
    public bool TrialError => first.Bound.Result is ErrorExpression;
    public bool TrialReported => PriorFailure.Of((Expression)first.Bound.Result);
    public bool TrialFailed => first.Failed;

    public IFailureValue ReadFlags(IEnumType flags)
    {
        return FlagsBinder.BindRead(node, receiver, (EnumType)flags, ctx, context);
    }

    public void Attempt()
    {
        first = ctx.Attempt(context, (child, builder) => child.Enums.Withhold(() =>
            IndexSuffixBinding.Element(node, new IndexBinder(node, receiver, child, builder))), replayIndexes: true);
    }

    public IFailureValue Apply()
    {
        return first.Apply().Result;
    }

    public void Lookup(bool projected)
    {
        candidates = Indexability.Indexers(receiver.Type, projected);
    }

    public int CandidateCount => candidates.Count;

    public bool Flattened(int ordinal)
    {
        return ValuePack.FlattenedSlot(candidates[ordinal].ParametersList) is not null;
    }

    public int FindReachable()
    {
        reachable = ReceiverAccess.Reachable(candidates, indexer => indexer.Modifiers, receiver.Type, ctx.Scope);
        return reachable.Count;
    }

    public void UseReachable()
    {
        candidates = reachable;
    }

    public void KeepFlattened()
    {
        candidates = [.. candidates.Where(candidate => ValuePack.FlattenedSlot(candidate.ParametersList) is not null)];
    }

    public void ReportComma(IndexArgumentNode first, int width)
    {
        var comma = first.Comma;
        context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseIncomplete, node, new Storm.Runtime.SourceSpan(comma.Span.Start, width),
            null, new TextValue($"'{comma.Lexeme}'"), new QuantityValue(comma.Start.Line));
    }

    public void FindPaths(bool projected)
    {
        paths = Indexability.Paths(receiver.Type, projected);
    }

    public IReadOnlyList<IFailureValue> Arguments => arguments;

    public void BindArguments()
    {
        written = new ArgumentListNode
        {
            Argument = new ValueArgumentArgumentNode { Expression = node.Index },
            Arguments = node.More.IsDefaultOrEmpty ? [] : [.. node.More.Select(value => new ValueArgumentArgumentNode { Expression = value.Expression })],
        };
        var bound = ArgumentBinder.Bind(written, candidates, ctx, context, Unwrapped as ConstructedType, paths, sourceReceiver: receiver.Type);
        arguments = bound.Arguments;
        empty = bound.EmptySpreads;
    }

    public void ChooseArguments()
    {
        (arguments, choice) = ArrayArguments.Choose(arguments, written, ctx, context, (values, retype) =>
            Indexability.Select(candidates, receiver.Type, values, context, ctx, paths, retype, !ctx.Enums.IsWithheld));
    }

    public IFailureValue BindIndex()
    {
        (var index, tried) = IndexTarget.Bind(node.Index, receiver.Type, ctx, context);
        arguments = [index];
        return index;
    }

    public bool Failed(IFailureValue value)
    {
        return PriorFailure.Of((Expression)value);
    }

    public bool IsRange(IMistType type)
    {
        return Indexability.IsRange(type);
    }

    public IMistType ContextualType => AssignmentTargets.ContextualTypeOf(receiver);
    public bool StorageFailed => AssignmentTargets.HasFailedType(receiver);
    public bool FailedLocal => receiver is LocalReferenceExpression { Local.IsFailed: true };
    public IMistType SliceType => Indexability.SliceType(receiver.Type, context);
    public IMistType Unwrapped => Indexability.Unwrapped(receiver.Type);

    public IMistType? ArrayElement(IMistType type)
    {
        return Indexability.ArrayElement(type);
    }

    public bool FailedSlot(IMistType? slot, bool storageFailed)
    {
        return PriorFailure.InTypeSlot(slot, storageFailed);
    }

    public bool HasTrial => tried is not null;

    public void UseTrial()
    {
        choice = tried!.Choice;
    }

    public void ChooseIndex()
    {
        choice = ctx.Enums.Choose(arguments, context, () => Indexability.Select(
            candidates, receiver.Type, Index, context, ctx, paths, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen);
    }

    public bool Unanswered => ArrayArguments.IsUnanswered(choice);
    public bool NonEmptyArray => ArrayArguments.IsNonEmpty(Index);

    public void RetypeArray()
    {
        choice = Indexability.Select(candidates, receiver.Type, Index, context, ctx, paths, retypesArrays: true);
    }

    public bool Ambiguous => choice.Ambiguous.Count > 0;
    public bool TakesIndex => Indexability.Takes(choice, Index.Type, context);
    public bool Writes => ctx.AccessAt(node).HasFlag(StorageAccess.Write);
    public HiddenMember? HiddenElement => UnknownViews.HiddenElement(receiver.Type);
    public bool RefusesElement => Indexability.RefusesElement(receiver.Type, candidates);

    public bool NeedsAnalysis(IFailureValue value)
    {
        return FailureDependency.NeedsAnalysis((Expression)value);
    }

    public void NotSliceable(bool defer)
    {
        Report(defer, () => ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.ReceiverNotSliceable, node,
            ProjectedWithholding.Frames(receiver.Type, "Item"), DiagnosticSnapshot.Type(receiver.Type)));
    }

    public void NotIndexable(bool defer)
    {
        Report(defer, () => ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.ReceiverNotIndexable, node,
            ProjectedWithholding.Frames(receiver.Type, "Item"), DiagnosticSnapshot.Type(receiver.Type)));
    }

    public void NotCountable(bool defer)
    {
        Report(defer, () => context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ReceiverNotCountable, node, null, DiagnosticSnapshot.Type(receiver.Type)));
    }

    private void Report(bool defer, Action report)
    {
        if(!defer)
        {
            report();
            return;
        }

        var withheld = context.Diagnostics.Withhold(report);
        pending = withheld.Occurrences.Single();
        withheld.Discard();
    }

    public IFailureValue Deferred(bool receiverOnly)
    {
        return new ErrorExpression(node, [receiver, Index], pending, fallbackInputs: receiverOnly ? [receiver] : null);
    }

    public IFailureValue Failure(IMistType? slot)
    {
        return new ErrorExpression(node, [receiver, .. arguments]) { FailedStorageType = slot };
    }

    public IFailureValue Simple(IMistType type)
    {
        return new IndexExpression(node, receiver, arguments, type);
    }

    public IIndexer? Declaration => choice.Selected;

    public IFailureValue RetainFailure()
    {
        return OverloadFailure.Retain(choice, candidates, arguments,
            $"indexer '{TypeDisplay.Mist(receiver.Type)}.this[]'", node, context.Diagnostics, [receiver, .. arguments],
            ProjectedWithholding.Frames(receiver.Type, "Item"));
    }

    public bool HasUnknown => UnknownViews.IsClosedWithUnknown(receiver.Type);
    public HiddenMember? HiddenIndexer => UnknownViews.Hidden(Selected, ctx.AccessAt(node), choice.Substitution, context);

    public void ReportHidden(HiddenMember hidden)
    {
        UnknownViews.Report(hidden, receiver.Type, node, context);
    }

    public IReadOnlyList<IConstructedType>? ChoicePath => choice.Path;
    public IReadOnlyList<IConstructedType> LookupPath => paths?.GetValueOrDefault(Selected) ?? Array.Empty<ConstructedType>();

    public void OwnReceiver()
    {
        (owned, slots) = ReceiverSlots.Own(receiver, Unwrapped as ConstructedType, Interner);
    }

    public void OwnPath(IReadOnlyList<IConstructedType> path)
    {
        (owned, slots) = ReceiverSlots.Own(receiver, Selected, Interner, (IReadOnlyList<ConstructedType>)path);
    }

    public bool HasSlots => slots.Count > 0;

    public void ReselectTrial()
    {
        through = IndexTarget.Reselect(candidates, owned!, tried!, ctx, context);
    }

    public void Reselect(bool projected)
    {
        through = Indexability.Select(candidates, owned!, arguments, context, binding: null,
            Indexability.Paths(owned!, projected), retypesArrays: false, readsEnums: true);
    }

    public IIndexer? Reselected => through.Selected;
    public IReadOnlyList<IConstructedType>? ReselectedPath => through.Path;

    public void AcceptReselection()
    {
        choice = through;
    }

    public void BindMember()
    {
        slice = Indexability.BindSelectedIndexer(Selected, choice.Substitution, node, ctx.Scope, context, recordCount: true);
    }

    public IMistType ResultType => Indexability.IndexerType(Selected, choice.Substitution, context);

    public IMistType Substitute(IMistType type)
    {
        return choice.Substitution.Apply(type, Interner);
    }

    public void Capture(IMistType result, IReadOnlyList<IMistType> storage)
    {
        captures = ReceiverSlots.Used(slots, [result, .. storage]);
    }

    public bool HasCollection => choice.Form.Collection is not null;
    public bool HasPack => choice.Form.HasValuePack;

    public void SettleArguments()
    {
        arguments = ArgumentBinder.Settle(arguments, choice.Form, choice.Substitution, ctx, context);
    }

    public void ConvertArguments()
    {
        arguments = ImplicitConversions.AtParameters(arguments, choice.Form, Interner, (ctx.Scope, context));
    }

    public void PlaceArguments()
    {
        arguments = OwnedProvenance.AtParameters(context.ProgramModel.Clones, arguments, Selected.ParametersList);
    }

    public IMistType? WrittenAgainst => Indexability.WrittenAgainst(choice);

    public IFailureValue Expanded(IMistType type, IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> storage, IMistType? parameter)
    {
        return new IndexExpression(node, receiver, arguments, type, choice.Form)
        {
            Indexer = Selected,
            ReceiverPath = (IReadOnlyList<ConstructedType>)path,
            ParameterTypes = storage,
            ParameterType = parameter,
            EmptySpreads = empty,
            Captures = captures,
        };
    }

    public bool HasSliceMethod => slice?.Method is not null;

    public void RecordCall()
    {
        context.ProgramModel.TaskDrops.RecordCall(ctx.EnclosingMethod, slice!.Method!);
    }

    public IFailureValue Slice(IMistType type)
    {
        return new IndexExpression(node, receiver, Index, type, choice.Form) { Slice = slice };
    }

    public bool IsIndex(IMistType type)
    {
        return Indexability.IsIndex(type);
    }

    public bool TakesInteger => Indexability.Takes(choice, context.Resolver.LookupWellKnown(WellKnownTypes.Int32), context);

    public PropertyResult? FindCount()
    {
        return Indexability.Count(receiver.Type, ctx.Scope);
    }

    public void RecordCount(PropertyResult count, IMistType position)
    {
        Indexability.RecordCount(count, receiver.Type, node, ctx.Scope, context);
        fromEnd = new CountedIndexer(Selected, position, count.Property) { CountPath = count.BaseConstructions };
    }

    public bool NeedsSettlement => Index is TupleLiteralExpression or ArrayLiteralExpression or UnboundLambdaExpression or UnboundContextualExpression;

    public IFailureValue SettleIndex()
    {
        return ArgumentBinder.Settle(arguments, choice.Form, choice.Substitution, ctx, context)[0];
    }

    public IMistType? Target => choice.Form.Arguments is [var match] ? match.Target : null;

    public IFailureValue ConvertIndex(IFailureValue index, IMistType? target)
    {
        return ImplicitConversions.At((Expression)index, target, Interner, (ctx.Scope, context));
    }

    public IFailureValue Single(IFailureValue index, IMistType type, IIndexer? declaration, IReadOnlyList<IConstructedType> path, IMistType? parameter)
    {
        return new IndexExpression(node, receiver, (Expression)index, type, choice.Form)
        {
            Indexer = (Indexer?)declaration,
            ReceiverPath = (IReadOnlyList<ConstructedType>)path,
            ParameterType = parameter,
            FromEnd = fromEnd,
            Captures = captures,
        };
    }
}