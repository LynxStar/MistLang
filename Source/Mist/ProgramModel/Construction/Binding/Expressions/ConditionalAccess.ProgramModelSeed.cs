using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct ConditionalMember
{
    public string Name { get; }
    public IMistType Type { get; }
    public LookupResult? Found { get; }
    public bool IsFailed { get; }
    public IMistType? BoundReceiver { get; }
    public IMistType? Present { get; }

    public ConditionalMember(
        string name, IMistType lifted, LookupResult? found, bool isFailed, IMistType? boundReceiver, IMistType? present)
    {
        Name = name;
        Type = lifted;
        Found = found;
        IsFailed = isFailed;
        BoundReceiver = boundReceiver;
        Present = present;
    }
}

internal interface IConditionalAccessSteps : IHiddenMemberSteps
{
    IMistType Error { get; }
    bool Admits(IMistType subject);
    bool IsImplicitCall(IFailureValue receiver);
    IFailureValue? Dropped(IFailureValue receiver);
    IMistType NonVoid(IMistType subject);
    MemberAnswer Resolve(IMistType owner, string name);
    bool HasMethods(LookupResult found);
    IFailureValue Group(IFailureValue receiver, string name, MemberAnswer answer, IMistType owner);
    IClosingSubstitution Close(MemberAnswer answer, IMistType owner);
    void RecordStorage(LookupResult found, IClosingSubstitution closing);
    IMistType MemberType(MemberAnswer answer, IMistType owner, IClosingSubstitution closing);
    IMistType Lift(IMistType subject);
    string StorageName(LookupResult found, string written);
    IFailureValue Access(IFailureValue receiver, ConditionalMember member);
}

internal static class ConditionalAccess
{
    public static IFailureValue Bind(IFailureValue receiver, string name, IConditionalAccessSteps steps)
    {
        if(!steps.Admits(receiver.Type))
        {
            return steps.Access(receiver, new ConditionalMember(name, steps.Error, null, false, null, null));
        }

        var source = name == "Drop" && steps.IsImplicitCall(receiver) ? steps.Dropped(receiver) ?? receiver : receiver;
        var owner = steps.NonVoid(source.Type);
        var answer = steps.Resolve(owner, name);
        if(steps.HasMethods(answer.Found))
        {
            return steps.Group(source, name, answer, owner);
        }

        if(MemberFailures.Hides(answer.Constructed, answer.Found, steps))
        {
            return steps.Access(source, new ConditionalMember(name, steps.Error, answer.Found, true, null, null));
        }

        var closing = steps.Close(answer, owner);
        steps.RecordStorage(answer.Found, closing);
        var present = steps.MemberType(answer, owner, closing);
        var lifted = steps.Lift(present);
        return steps.Access(source, new ConditionalMember(
            steps.StorageName(answer.Found, name), lifted, answer.Found, answer.IsReported, owner, present));
    }
}