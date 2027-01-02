using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IHiddenMemberSteps
{
    bool IsClosedWithUnknown(IConstructedType owner);
    HiddenMember? Hidden(LookupResult found, IConstructedType owner);
    void ReportHidden(HiddenMember hidden, IConstructedType owner);
}

internal interface IWithheldBinding
{
    IFailureValue Value { get; }
    int Count { get; }
    void Commit();
    void Discard();
}

internal interface IReceiverFailureSteps
{
    bool NeedsAnalysis(IFailureValue receiver);
    IWithheldBinding Withhold(Func<IFailureValue> bind);
    IFailureValue Deferred(IWithheldBinding withheld, IReadOnlyList<IFailureValue> children, IFailureValue fallback);
}

internal static class MemberFailures
{
    public static IFailureValue Retain(
        IFailureValue receiver, Func<IFailureValue> bind, IReadOnlyList<IFailureValue>? arguments, IReceiverFailureSteps steps)
    {
        if(!steps.NeedsAnalysis(receiver))
        {
            return bind();
        }

        var withheld = steps.Withhold(bind);
        if(withheld.Count == 1)
        {
            withheld.Discard();
            return steps.Deferred(withheld, [receiver, .. arguments ?? []], receiver);
        }

        withheld.Commit();
        return withheld.Value;
    }

    public static bool Hides(IConstructedType? constructed, LookupResult found, IHiddenMemberSteps steps)
    {
        if(constructed is { } owner && found is FieldResult or PropertyResult
            && steps.IsClosedWithUnknown(owner) && steps.Hidden(found, owner) is { } hidden)
        {
            steps.ReportHidden(hidden, owner);
            return true;
        }

        return false;
    }
}