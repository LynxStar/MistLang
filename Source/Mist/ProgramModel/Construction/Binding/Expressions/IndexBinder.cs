using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// <c>a[x]</c> yields an element or a sub-sequence depending on what <c>x</c> IS, so the receiver alone
/// cannot type it. An element access into a receiver that declares indexers selects one by the index, as
/// a call selects a method by its arguments, and is refused as a call is when none or several could take
/// it. A range uses the same selection, with an indexer supplied by CLR projection when the
/// receiver supports C#'s implicit range protocol. The index is tried in several ways before one is chosen, and an
/// enum inside it is read as its underlying value only where the whole access fails without that.
/// </summary>
internal static class IndexBinder
{
    internal static Expression Bind(
        IndexSuffixPostfixSuffixNode node, Expression receiver, BindingContext ctx, BuilderContext context)
    {
        if(node.More.IsDefaultOrEmpty && FlagsBinder.Indexed(receiver, context) is { } flags)
        {
            return FlagsBinder.BindRead(node, receiver, flags, ctx, context);
        }

        if(ctx.Enums.IsWithheld)
        {
            return BindElement(node, receiver, ctx, context);
        }

        var first = ctx.Attempt(context, (child, builder) => child.Enums.Withhold(() => BindElement(node, receiver, child, builder)), replayIndexes: true);
        var (bound, wantsEnums) = first.Bound;
        return wantsEnums && (bound is ErrorExpression || PriorFailure.Of(bound) || first.Failed)
            ? BindElement(node, receiver, ctx, context)
            : first.Apply().Result;
    }

    private static Expression BindElement(
        IndexSuffixPostfixSuffixNode node, Expression receiver, BindingContext ctx, BuilderContext context)
    {
        var candidates = Indexability.Indexers(receiver.Type);
        if(!node.More.IsDefaultOrEmpty || candidates.Any(candidate => ValuePack.FlattenedSlot(candidate.ParametersList) is not null))
        {
            return BindArguments(node, receiver, candidates, ctx, context);
        }

        var (index, tried) = IndexTarget.Bind(node.Index, receiver.Type, ctx, context);

        var isRange = Indexability.IsRange(index.Type);
        var receiverType = AssignmentTargets.ContextualTypeOf(receiver);
        var elementType = Indexability.ArrayElement(receiverType);
        var failedSlot = isRange && elementType is not ErrorType
            ? null
            : elementType ?? (receiverType as ErrorType);
        var storageTypeFailed = AssignmentTargets.HasFailedType(receiver)
            || (elementType is ErrorType && receiver is LocalReferenceExpression { Local.IsFailed: true });
        var slotFailed = PriorFailure.InTypeSlot(failedSlot, storageTypeFailed);
        if(slotFailed || PriorFailure.Of(receiver) || PriorFailure.Of(index))
        {
            return new ErrorExpression(node, [receiver, index]) { FailedStorageType = slotFailed ? failedSlot : null };
        }

        if(isRange && Indexability.SliceType(receiver.Type, context) is not ErrorType and var sliced)
        {
            return new IndexExpression(node, receiver, index, sliced);
        }

        var declared = isRange ? Indexability.Indexers(receiver.Type, includeProjectedRange: true) : candidates;
        var reachable = ReceiverAccess.Reachable(declared, indexer => indexer.Modifiers, receiver.Type, ctx.Scope);
        var indexers = reachable.Count == 0 ? declared : reachable;
        var paths = indexers.Count == 0 ? null : Indexability.Paths(receiver.Type, includeProjectedRange: isRange);
        var choice = indexers.Count == 0 ? null : tried?.Choice
            ?? ctx.Enums.Choose([index], context, () => Indexability.Select(
                indexers, receiver.Type, index, context, ctx, paths, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen);

        if(choice is not null && ArrayArguments.IsUnanswered(choice) && ArrayArguments.IsNonEmpty(index))
        {
            choice = Indexability.Select(indexers, receiver.Type, index, context, ctx, paths, retypesArrays: true);
        }

        var indexerTakesRange = choice is { Ambiguous.Count: > 0 } || Indexability.Takes(choice, index.Type, context);
        var access = ctx.AccessAt(node);
        var arrayElement = Indexability.ArrayElement(Indexability.Unwrapped(receiver.Type));

        if(isRange && !indexerTakesRange)
        {
            return RefuseSlice(node, receiver, index, context);
        }

        if(choice is null)
        {
            if(arrayElement is { } element)
            {
                if(access.HasFlag(StorageAccess.Write) && UnknownViews.HiddenElement(receiver.Type) is { } hiddenElement)
                {
                    UnknownViews.Report(hiddenElement, receiver.Type, node, context);
                    return new ErrorExpression(node, [receiver, index]);
                }

                return new IndexExpression(node, receiver, index, element);
            }

            if(!Indexability.RefusesElement(receiver.Type, indexers))
            {
                return new IndexExpression(node, receiver, index, ErrorType.Instance);
            }

            if(FailureDependency.NeedsAnalysis(receiver) || FailureDependency.NeedsAnalysis(index))
            {
                var pending = context.Diagnostics.Withhold(() => ReportNotIndexable(receiver.Type, node, context));
                var diagnostic = pending.Occurrences.Single();
                pending.Discard();
                return new ErrorExpression(node, [receiver, index], diagnostic);
            }

            ReportNotIndexable(receiver.Type, node, context);
            return new ErrorExpression(node, [receiver, index]);
        }

        return BindSelected(node, receiver, [index], [], indexers, paths, choice, tried, arrayElement, ctx, context);
    }

    private static Expression BindArguments(
        IndexSuffixPostfixSuffixNode node, Expression receiver, IReadOnlyList<Indexer> declared, BindingContext ctx, BuilderContext context)
    {
        var reachable = ReceiverAccess.Reachable(declared, indexer => indexer.Modifiers, receiver.Type, ctx.Scope);
        var available = reachable.Count == 0 ? declared : reachable;
        var candidates = available;
        if(!node.More.IsDefaultOrEmpty)
        {
            candidates = [.. available.Where(candidate => ValuePack.FlattenedSlot(candidate.ParametersList) is not null)];
            if(candidates.Count == 0)
            {
                var comma = node.More[0].Comma;
                context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseIncomplete, node, new Storm.Runtime.SourceSpan(comma.Span.Start, 0),
                    null, new TextValue($"'{comma.Lexeme}'"), new QuantityValue(comma.Start.Line));
                return new ErrorExpression(node, [receiver]);
            }
        }

        var written = new ArgumentListNode
        {
            Argument = new ValueArgumentArgumentNode { Expression = node.Index },
            Arguments = node.More.IsDefaultOrEmpty ? [] : [.. node.More.Select(value => new ValueArgumentArgumentNode { Expression = value.Expression })],
        };
        var paths = Indexability.Paths(receiver.Type, includeProjectedRange: false);
        var bound = ArgumentBinder.Bind(written, candidates, ctx, context, Indexability.Unwrapped(receiver.Type) as ConstructedType, paths, sourceReceiver: receiver.Type);
        if(PriorFailure.Of(receiver) || bound.Arguments.Any(PriorFailure.Of))
        {
            return new ErrorExpression(node, [receiver, .. bound.Arguments]);
        }

        var (arguments, choice) = ArrayArguments.Choose(bound.Arguments, written, ctx, context, (values, retype) =>
            Indexability.Select(candidates, receiver.Type, values, context, ctx, paths, retype, !ctx.Enums.IsWithheld));
        return BindSelected(node, receiver, arguments, bound.EmptySpreads, candidates, paths, choice, null, null, ctx, context);
    }

    private static Expression BindSelected(
        IndexSuffixPostfixSuffixNode node, Expression receiver, IReadOnlyList<Expression> arguments, IReadOnlyList<EmptySpread> empty,
        IReadOnlyList<Indexer> indexers, IReadOnlyDictionary<Indexer, IReadOnlyList<ConstructedType>>? paths, OverloadChoice<Indexer> choice,
        IndexTarget.Tried? tried, IMistType? arrayElement, BindingContext ctx, BuilderContext context)
    {
        if(choice.Selected is not { } selected)
        {
            return OverloadFailure.Retain(
                choice, indexers, arguments,
                $"indexer '{TypeDisplay.Mist(receiver.Type)}.this[]'", node, context.Diagnostics, [receiver, .. arguments],
                ProjectedWithholding.Frames(receiver.Type, "Item"));
        }

        if(UnknownViews.IsClosedWithUnknown(receiver.Type) && UnknownViews.Hidden(selected, ctx.AccessAt(node), choice.Substitution, context) is { } hidden)
        {
            UnknownViews.Report(hidden, receiver.Type, node, context);
            return new ErrorExpression(node, [receiver, .. arguments]);
        }

        var interner = context.ProgramModel.TypeInterner;
        var path = choice.Path ?? paths?.GetValueOrDefault(selected) ?? [];
        var (owned, slots) = selected.Modifiers.IsIntrinsic ? (null, []) : ReceiverSlots.Own(receiver, Indexability.Unwrapped(receiver.Type) as ConstructedType, interner);

        if(slots.Count == 0 && !selected.Modifiers.IsIntrinsic)
        {
            (owned, slots) = ReceiverSlots.Own(receiver, selected, interner, path);
        }

        if(slots.Count > 0 && Selected(indexers, owned!, arguments, tried, ctx, context) is { Selected: { } reselected } through && ReferenceEquals(reselected, selected)
            && (through.Path is not { } within || path.TakeLast(within.Count).SequenceEqual(within)))
        {
            choice = through;
        }
        else
        {
            slots = [];
        }

        var slice = Indexability.BindSelectedIndexer(selected, choice.Substitution, node, ctx.Scope, context, recordCount: true);
        var type = arrayElement ?? Indexability.IndexerType(selected, choice.Substitution, context);
        var storage = selected.ParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter.Type, interner));
        var captures = ReceiverSlots.Used(slots, [type, .. storage]);
        if(choice.Form.Collection is not null || choice.Form.HasValuePack)
        {
            var values = ArgumentBinder.Settle(arguments, choice.Form, choice.Substitution, ctx, context);
            var placed = OwnedProvenance.AtParameters(context.ProgramModel.Clones,
                ImplicitConversions.AtParameters(values, choice.Form, interner, (ctx.Scope, context)), selected.ParametersList);
            return new IndexExpression(node, receiver, placed, type, choice.Form)
            {
                Indexer = selected,
                ReceiverPath = path,
                ParameterTypes = storage,
                ParameterType = Indexability.WrittenAgainst(choice),
                EmptySpreads = empty,
                Captures = captures,
            };
        }

        var index = arguments[0];
        if(slice is { Method: { } method })
        {
            context.ProgramModel.TaskDrops.RecordCall(ctx.EnclosingMethod, method);
            return new IndexExpression(node, receiver, index, type, choice.Form) { Slice = slice };
        }

        CountedIndexer? fromEnd = null;
        var readsPosition = !selected.Modifiers.IsIntrinsic && Indexability.IsIndex(index.Type) && storage is [var key] && !Indexability.IsIndex(key);
        var takesPosition = readsPosition && Indexability.Takes(choice, context.Resolver.LookupWellKnown(WellKnownTypes.Int32), context);

        if(takesPosition && storage is [var position])
        {
            if(Indexability.Count(receiver.Type, ctx.Scope) is { Property: var count } found)
            {
                Indexability.RecordCount(found, receiver.Type, node, ctx.Scope, context);
                fromEnd = new CountedIndexer(selected, position, count) { CountPath = found.BaseConstructions };
            }
            else
            {
                if(FailureDependency.NeedsAnalysis(receiver))
                {
                    var pending = context.Diagnostics.Withhold(reportNotCountable);
                    var diagnostic = pending.Occurrences.Single();
                    pending.Discard();
                    return new ErrorExpression(node, [receiver, index], diagnostic, fallbackInputs: [receiver]);
                }

                reportNotCountable();

                void reportNotCountable()
                {
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ReceiverNotCountable, node, null, DiagnosticSnapshot.Type(receiver.Type));
                }
            }
        }

        var settled = index is TupleLiteralExpression or ArrayLiteralExpression or UnboundLambdaExpression or UnboundContextualExpression
            ? ArgumentBinder.Settle([index], choice.Form, choice.Substitution, ctx, context)[0]
            : index;
        var target = choice.Form.Arguments is [var match] ? match.ConversionTarget : null;
        var converted = ImplicitConversions.At(settled, target, interner, (ctx.Scope, context));

        return new IndexExpression(node, receiver, converted, type, choice.Form)
        {
            Indexer = selected.Modifiers.IsIntrinsic ? null : selected,
            ReceiverPath = path,
            ParameterType = !Indexability.IsIndex(index.Type) || (readsPosition && !takesPosition) ? target : null,
            FromEnd = fromEnd,
            Captures = captures,
        };
    }

    private static OverloadChoice<Indexer> Selected(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, IReadOnlyList<Expression> arguments, IndexTarget.Tried? tried, BindingContext ctx, BuilderContext context)
    {
        return tried is null
            ? Indexability.Select(
                indexers, receiverType, arguments, context, binding: null, Indexability.Paths(receiverType, arguments is [var index] && Indexability.IsRange(index.Type)),
                retypesArrays: false, readsEnums: true)
            : IndexTarget.Reselect(indexers, receiverType, tried, ctx, context);
    }

    private static void ReportNotIndexable(IMistType receiverType, IndexSuffixPostfixSuffixNode node, BuilderContext context)
    {
        ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.ReceiverNotIndexable, node,
            ProjectedWithholding.Frames(receiverType, "Item"), DiagnosticSnapshot.Type(receiverType));
    }

    private static Expression RefuseSlice(
        IndexSuffixPostfixSuffixNode node, Expression receiver, Expression index, BuilderContext context)
    {
        if(FailureDependency.NeedsAnalysis(receiver) || FailureDependency.NeedsAnalysis(index))
        {
            var pending = context.Diagnostics.Withhold(() => ReportNotSliceable(receiver.Type, node, context));
            var diagnostic = pending.Occurrences.Single();
            pending.Discard();
            return new ErrorExpression(node, [receiver, index], diagnostic);
        }

        ReportNotSliceable(receiver.Type, node, context);
        return new ErrorExpression(node, [receiver, index]);
    }

    private static void ReportNotSliceable(IMistType receiverType, IndexSuffixPostfixSuffixNode node, BuilderContext context)
    {
        ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.ReceiverNotSliceable, node,
            ProjectedWithholding.Frames(receiverType, "Item"), DiagnosticSnapshot.Type(receiverType));
    }
}