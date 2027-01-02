using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IIndexSuffixSteps
{
    IFailureValue Receiver { get; }
    IMistType Error { get; }
    IEnumType? Flags { get; }
    IFailureValue ReadFlags(IEnumType flags);
    bool Withheld { get; }
    void Attempt();
    bool Wanted { get; }
    bool TrialError { get; }
    bool TrialReported { get; }
    bool TrialFailed { get; }
    IFailureValue Apply();

    void Lookup(bool projected);
    int CandidateCount { get; }
    bool Flattened(int ordinal);
    int FindReachable();
    void UseReachable();
    void KeepFlattened();
    void ReportComma(IndexArgumentNode first, int width);
    void FindPaths(bool projected);
    void BindArguments();
    IReadOnlyList<IFailureValue> Arguments { get; }
    void ChooseArguments();
    IFailureValue BindIndex();
    bool Failed(IFailureValue value);
    bool IsRange(IMistType valueType);
    IMistType ContextualType { get; }
    IMistType? ArrayElement(IMistType valueType);
    bool StorageFailed { get; }
    bool FailedLocal { get; }
    bool FailedSlot(IMistType? slot, bool storageFailed);
    IMistType SliceType { get; }
    IMistType Unwrapped { get; }
    bool HasTrial { get; }
    void UseTrial();
    void ChooseIndex();
    bool Unanswered { get; }
    bool NonEmptyArray { get; }
    void RetypeArray();
    bool Ambiguous { get; }
    bool TakesIndex { get; }
    bool Writes { get; }
    HiddenMember? HiddenElement { get; }
    bool RefusesElement { get; }
    bool NeedsAnalysis(IFailureValue value);
    void NotSliceable(bool defer);
    void NotIndexable(bool defer);
    void NotCountable(bool defer);
    IFailureValue Deferred(bool receiverOnly);
    IFailureValue Failure(IMistType? slot);
    IFailureValue Simple(IMistType valueType);

    IIndexer? Declaration { get; }
    IFailureValue RetainFailure();
    bool HasUnknown { get; }
    HiddenMember? HiddenIndexer { get; }
    void ReportHidden(HiddenMember hidden);
    IReadOnlyList<IConstructedType>? ChoicePath { get; }
    IReadOnlyList<IConstructedType> LookupPath { get; }
    void OwnReceiver();
    void OwnPath(IReadOnlyList<IConstructedType> path);
    bool HasSlots { get; }
    void ReselectTrial();
    void Reselect(bool projected);
    IIndexer? Reselected { get; }
    IReadOnlyList<IConstructedType>? ReselectedPath { get; }
    void AcceptReselection();
    void BindMember();
    IMistType ResultType { get; }
    IMistType Substitute(IMistType valueType);
    void Capture(IMistType result, IReadOnlyList<IMistType> storage);
    bool HasCollection { get; }
    bool HasPack { get; }
    void SettleArguments();
    void ConvertArguments();
    void PlaceArguments();
    IMistType? WrittenAgainst { get; }
    IFailureValue Expanded(IMistType valueType, IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> storage, IMistType? parameter);
    bool HasSliceMethod { get; }
    void RecordCall();
    IFailureValue Slice(IMistType valueType);
    bool IsIndex(IMistType valueType);
    bool TakesInteger { get; }
    PropertyResult? FindCount();
    void RecordCount(PropertyResult count, IMistType position);
    bool NeedsSettlement { get; }
    IFailureValue SettleIndex();
    IMistType? Target { get; }
    IFailureValue ConvertIndex(IFailureValue index, IMistType? target);
    IFailureValue Single(IFailureValue index, IMistType valueType, IIndexer? declaration, IReadOnlyList<IConstructedType> path, IMistType? parameter);
}

internal static class IndexSuffixBinding
{
    public static IFailureValue Bind(IndexSuffixPostfixSuffixNode node, IIndexSuffixSteps steps)
    {
        if(node.More.IsDefaultOrEmpty && steps.Flags is IEnumType flags)
        {
            return steps.ReadFlags(flags);
        }

        if(!steps.Withheld)
        {
            steps.Attempt();
            if(!steps.Wanted || !(steps.TrialError || steps.TrialReported || steps.TrialFailed))
            {
                return steps.Apply();
            }
        }

        return Element(node, steps);
    }

    public static IFailureValue Element(IndexSuffixPostfixSuffixNode node, IIndexSuffixSteps steps)
    {
        steps.Lookup(false);
        if(!node.More.IsDefaultOrEmpty || HasFlattened(steps))
        {
            return Arguments(node, steps);
        }

        var index = steps.BindIndex();
        var range = steps.IsRange(index.Type);
        var receiver = steps.ContextualType;
        var element = steps.ArrayElement(receiver);
        var failedElement = ReferenceEquals(element, steps.Error);
        IMistType? slot = null;
        if(!range || failedElement)
        {
            slot = element;
            if(slot is null && ReferenceEquals(receiver, steps.Error))
            {
                slot = receiver;
            }
        }

        if(steps.FailedSlot(slot, steps.StorageFailed || (failedElement && steps.FailedLocal)))
        {
            return steps.Failure(slot);
        }

        if(steps.Failed(steps.Receiver) || steps.Failed(index))
        {
            return steps.Failure(null);
        }

        if(range)
        {
            var sliced = steps.SliceType;
            if(!ReferenceEquals(sliced, steps.Error))
            {
                return steps.Simple(sliced);
            }

            steps.Lookup(true);
        }

        if(steps.FindReachable() > 0)
        {
            steps.UseReachable();
        }

        var hasCandidates = steps.CandidateCount > 0;
        if(hasCandidates)
        {
            steps.FindPaths(range);
            if(steps.HasTrial)
            {
                steps.UseTrial();
            }
            else
            {
                steps.ChooseIndex();
            }

            if(steps.Unanswered && steps.NonEmptyArray)
            {
                steps.RetypeArray();
            }
        }

        var takes = hasCandidates && (steps.Ambiguous || steps.TakesIndex);
        var writes = steps.Writes;
        var array = steps.ArrayElement(steps.Unwrapped);
        if(range && !takes)
        {
            return Refuse(steps, index, true);
        }

        if(hasCandidates)
        {
            return Selected(steps, array);
        }

        if(array is IMistType item)
        {
            if(writes && steps.HiddenElement is HiddenMember hidden)
            {
                steps.ReportHidden(hidden);
                return steps.Failure(null);
            }

            return steps.Simple(item);
        }

        if(!steps.RefusesElement)
        {
            return steps.Simple(steps.Error);
        }

        return Refuse(steps, index, false);
    }

    private static IFailureValue Refuse(IIndexSuffixSteps steps, IFailureValue index, bool range)
    {
        var defer = steps.NeedsAnalysis(steps.Receiver) || steps.NeedsAnalysis(index);
        if(range)
        {
            steps.NotSliceable(defer);
        }
        else
        {
            steps.NotIndexable(defer);
        }

        if(defer)
        {
            return steps.Deferred(false);
        }

        return steps.Failure(null);
    }

    private static bool HasFlattened(IIndexSuffixSteps steps)
    {
        for(var i = 0; i < steps.CandidateCount; i++)
        {
            if(steps.Flattened(i))
            {
                return true;
            }
        }

        return false;
    }

    private static IFailureValue Arguments(IndexSuffixPostfixSuffixNode node, IIndexSuffixSteps steps)
    {
        if(steps.FindReachable() > 0)
        {
            steps.UseReachable();
        }

        if(!node.More.IsDefaultOrEmpty)
        {
            steps.KeepFlattened();
            if(steps.CandidateCount == 0)
            {
                steps.ReportComma(node.More[0], 0);
                return steps.Failure(null);
            }
        }

        steps.FindPaths(false);
        steps.BindArguments();
        if(steps.Failed(steps.Receiver))
        {
            return steps.Failure(null);
        }

        foreach(var argument in steps.Arguments)
        {
            if(steps.Failed(argument))
            {
                return steps.Failure(null);
            }
        }

        steps.ChooseArguments();
        return Selected(steps, null);
    }

    public static bool Matches(IIndexer selected, IReadOnlyList<IConstructedType> path, IIndexer? other, IReadOnlyList<IConstructedType>? suffix)
    {
        if(!ReferenceEquals(selected, other))
        {
            return false;
        }

        if(suffix is IReadOnlyList<IConstructedType> within)
        {
            var offset = path.Count - within.Count;
            if(offset < 0)
            {
                return false;
            }

            for(var i = 0; i < within.Count; i++)
            {
                if(!ReferenceEquals(path[offset + i], within[i]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool Own(IIndexSuffixSteps steps, IIndexer selected, IReadOnlyList<IConstructedType> path)
    {
        if(selected.Modifiers.IsIntrinsic)
        {
            return false;
        }

        steps.OwnReceiver();
        if(!steps.HasSlots)
        {
            steps.OwnPath(path);
        }

        if(!steps.HasSlots)
        {
            return false;
        }

        if(steps.HasTrial)
        {
            steps.ReselectTrial();
        }
        else
        {
            steps.Reselect(steps.Arguments.Count == 1 && steps.IsRange(steps.Arguments[0].Type));
        }

        if(!Matches(selected, path, steps.Reselected, steps.ReselectedPath))
        {
            return false;
        }

        steps.AcceptReselection();
        return true;
    }

    private static IFailureValue Selected(IIndexSuffixSteps steps, IMistType? element)
    {
        if(steps.Declaration is IIndexer selected)
        {
            if(steps.HasUnknown && steps.HiddenIndexer is HiddenMember hidden)
            {
                steps.ReportHidden(hidden);
                return steps.Failure(null);
            }

            var path = steps.ChoicePath ?? steps.LookupPath;
            var ownsSlots = Own(steps, selected, path);
            steps.BindMember();
            var result = element ?? steps.ResultType;
            var storage = new List<IMistType>(selected.Parameters.Count);
            foreach(var parameter in selected.Parameters)
            {
                storage.Add(steps.Substitute(parameter.Type));
            }

            if(ownsSlots)
            {
                steps.Capture(result, storage);
            }

            if(steps.HasCollection || steps.HasPack)
            {
                steps.SettleArguments();
                steps.ConvertArguments();
                steps.PlaceArguments();
                return steps.Expanded(result, path, storage, steps.WrittenAgainst);
            }

            if(steps.HasSliceMethod)
            {
                steps.RecordCall();
                return steps.Slice(result);
            }

            return Single(steps, selected, result, path, storage);
        }

        return steps.RetainFailure();
    }

    private static IFailureValue Single(IIndexSuffixSteps steps, IIndexer selected, IMistType result,
        IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> storage)
    {
        var index = steps.Arguments[0];
        var isIntrinsic = selected.Modifiers.IsIntrinsic;
        var position = steps.IsIndex(index.Type);
        var reads = !isIntrinsic && position && storage.Count == 1 && !steps.IsIndex(storage[0]);
        var takes = reads && steps.TakesInteger;
        if(takes)
        {
            if(steps.FindCount() is PropertyResult count)
            {
                steps.RecordCount(count, storage[0]);
            }
            else
            {
                var defer = steps.NeedsAnalysis(steps.Receiver);
                steps.NotCountable(defer);
                if(defer)
                {
                    return steps.Deferred(true);
                }
            }
        }

        if(steps.NeedsSettlement)
        {
            index = steps.SettleIndex();
        }

        var target = steps.Target;
        var converted = steps.ConvertIndex(index, target);
        var declaration = selected;
        if(isIntrinsic)
        {
            declaration = null;
        }

        if(position && (!reads || takes))
        {
            target = null;
        }

        return steps.Single(converted, result, declaration, path, target);
    }
}