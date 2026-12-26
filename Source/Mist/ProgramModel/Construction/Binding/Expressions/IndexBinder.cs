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
        if(FlagsBinder.Indexed(receiver, context) is { } flags)
        {
            return FlagsBinder.BindRead(node, receiver, flags, ctx, context);
        }

        if(ctx.Enums.IsWithheld)
        {
            return BindElement(node, receiver, ctx, context);
        }

        var untouched = ctx.Scope.Remember();
        var (bound, keepRecords) = (default(Expression)!, default(Action)!);
        var wantsEnums = false;
        var reported = context.Diagnostics.Withhold(() => ((bound, wantsEnums), keepRecords) = context.ProgramModel.Attempting(
            () => ctx.Enums.Withhold(() => BindElement(node, receiver, ctx, context)), keepsTree: true));

        if(wantsEnums && (bound is ErrorExpression || PriorFailure.Of(bound) || reported.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)))
        {
            reported.Discard();
            untouched();
            return BindElement(node, receiver, ctx, context);
        }

        reported.Commit();
        keepRecords();
        return bound;
    }

    private static Expression BindElement(
        IndexSuffixPostfixSuffixNode node, Expression receiver, BindingContext ctx, BuilderContext context)
    {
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

        var declared = Indexability.Indexers(receiver.Type, includeProjectedRange: isRange);
        var reachable = ReceiverAccess.Reachable(declared, indexer => indexer.Modifiers, receiver.Type, ctx.Scope);
        var indexers = reachable.Count == 0 ? declared : reachable;
        var paths = indexers.Count == 0 ? null : Indexability.Paths(receiver.Type, includeProjectedRange: isRange);
        if(tried is null && indexers.Count > 1 && PositionArguments.IsChosenHere(indexers.Select(indexer => indexer.Modifiers)))
        {
            index = PositionArguments.Choose(index, ctx, context, tried => ctx.Enums.Choose([tried], context, () => Indexability.Select(
                indexers, receiver.Type, tried, context, ctx, paths, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen).Selected);
        }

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

        if(choice.Selected is not { } selected)
        {
            return OverloadFailure.Retain(
                choice, indexers, [index],
                $"indexer '{TypeDisplay.Mist(receiver.Type)}.this[]'", node, context.Diagnostics, [receiver, index],
                ProjectedWithholding.Frames(receiver.Type, "Item"));
        }

        if(UnknownViews.IsClosedWithUnknown(receiver.Type) && UnknownViews.Hidden(selected, access, choice.Substitution, context) is { } hidden)
        {
            UnknownViews.Report(hidden, receiver.Type, node, context);
            return new ErrorExpression(node, [receiver, index]);
        }

        var interner = context.ProgramModel.TypeInterner;
        var path = choice.Path ?? paths?.GetValueOrDefault(selected) ?? [];
        var (owned, slots) = selected.Modifiers.IsIntrinsic ? (null, []) : ReceiverSlots.Own(receiver, Indexability.Unwrapped(receiver.Type) as ConstructedType, interner);

        if(slots.Count == 0 && !selected.Modifiers.IsIntrinsic)
        {
            (owned, slots) = ReceiverSlots.Own(receiver, selected, interner, path);
        }

        if(slots.Count > 0 && Selected(indexers, owned!, index, tried, ctx, context) is { Selected: { } reselected } through && ReferenceEquals(reselected, selected)
            && (through.Path is not { } within || path.TakeLast(within.Count).SequenceEqual(within)))
        {
            choice = through;
        }
        else
        {
            slots = [];
        }

        Indexability.RecordIndexer(selected, choice.Substitution, node, ctx.Scope, context, recordCount: true);
        var type = arrayElement ?? Indexability.IndexerType(selected, choice.Substitution, context);
        if(selected.ProjectedSlice is { Method: { } method } projected)
        {
            context.ProgramModel.TaskDrops.RecordCall(ctx.EnclosingMethod, method);
            return new IndexExpression(node, receiver, index, type) { Slice = projected };
        }

        var parameterTypes = selected.ParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter.Type, interner));
        CountedIndexer? fromEnd = null;
        var readsPosition = !selected.Modifiers.IsIntrinsic && Indexability.IsIndex(index.Type) && parameterTypes is [_] && !Indexability.IsIndex(parameterTypes[0]);
        var takesPosition = readsPosition && Indexability.Takes(choice, context.Resolver.LookupWellKnown(WellKnownTypes.Int32), context);

        if(takesPosition && parameterTypes is [var position])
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

        var settled = index is TupleLiteralExpression or ArrayLiteralExpression
            ? ArgumentBinder.Settle([index], selected.ParametersList, choice.Substitution, ctx, context)[0]
            : index;
        var converted = ImplicitConversions.At(settled, parameterTypes.FirstOrDefault(), interner, (ctx.Scope, context));

        return new IndexExpression(node, receiver, converted, type)
        {
            Indexer = selected.Modifiers.IsIntrinsic ? null : selected,
            ReceiverPath = path,
            ParameterType = parameterTypes is [var slot] && (!Indexability.IsIndex(index.Type) || (readsPosition && !takesPosition)) ? slot : null,
            FromEnd = fromEnd,
            Captures = ReceiverSlots.Used(slots, [type, .. parameterTypes]),
        };
    }

    private static OverloadChoice<Indexer> Selected(
        IReadOnlyList<Indexer> indexers, IMistType receiverType, Expression index, IndexTarget.Tried? tried, BindingContext ctx, BuilderContext context)
    {
        return tried is null
            ? Indexability.Select(
                indexers, receiverType, index, context, binding: null, Indexability.Paths(receiverType, Indexability.IsRange(index.Type)), readsEnums: true)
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