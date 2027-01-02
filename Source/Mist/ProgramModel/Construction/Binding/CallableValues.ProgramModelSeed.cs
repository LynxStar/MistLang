using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ICalleeAccess
{
    IFailureValue Receiver { get; }
    IMistType? NamedReceiver { get; }
    LookupResult? Member { get; }
    bool IsConditional { get; }
    IMistType? PresentType { get; }
}

internal interface ICallee
{
    IFailureValue Value { get; }
    string? Name { get; }
    IMistType? NamedType { get; }
    bool IsPlaceholder { get; }
    bool IsReported { get; }
    ICalleeAccess? Access { get; }
}

internal readonly struct ExtensionAnswer
{
    public LookupResult Found { get; }
    public IConstructedType? Constructed { get; }

    public ExtensionAnswer(LookupResult found, IConstructedType? constructed)
    {
        Found = found;
        Constructed = constructed;
    }
}

internal readonly struct CallRefusal
{
    public IMistType Type { get; }
    public string? Name { get; }
    public IReadOnlyList<string> Offering { get; }

    public CallRefusal(IMistType refused, string? name, IReadOnlyList<string> offering)
    {
        Type = refused;
        Name = name;
        Offering = offering;
    }
}

internal interface ICallabilityQueries
{
    IMistType Expand(IMistType subject);
    IMistType Present(IMistType subject);
    IFunctionType? Shape(IMistType subject);
    bool IsUnsettled(IMistType subject);
    bool AnswersMembers(IMistType subject);
    IMistType TypeValue();
    ExtensionAnswer FindExtensions(IMistType receiver, bool isStatic);
    IReadOnlyList<IMethod>? Methods(LookupResult found);
    IFailureValue Group(ExtensionAnswer answer);
    IReadOnlyList<string> Offering(IMistType receiver, string name, bool isStatic);
}

internal static class CallableValues
{
    public static bool IsCallable(IMistType subject, ICallabilityQueries queries)
    {
        var present = queries.Present(queries.Expand(subject));
        if(!ReferenceEquals(present, subject))
        {
            return IsCallable(present, queries);
        }

        if(subject is IRefinedType refined)
        {
            return IsCallable(refined.BaseType, queries);
        }

        if(subject is INewtype named && named.SourceType is IMistType source)
        {
            return IsCallable(source, queries);
        }

        return queries.Shape(subject) is not null;
    }

    public static IFailureValue? ExtensionGroup(ICallee callee, ICallabilityQueries queries)
    {
        if(callee.Access is ICalleeAccess access
            && (access.Member is FieldResult || access.Member is PropertyResult)
            && IsRefusable(callee, queries))
        {
            var answer = queries.FindExtensions(ReceiverType(access, queries), access.NamedReceiver is not null);
            if(queries.Methods(answer.Found) is IReadOnlyList<IMethod> methods && methods.Count > 0)
            {
                return queries.Group(answer);
            }
        }

        return null;
    }

    public static CallRefusal? RefusalOf(ICallee callee, ICallabilityQueries queries)
    {
        var read = callee.Value.Type;
        if(callee.NamedType is IMistType named && !callee.IsReported)
        {
            if(ReferenceEquals(read, named))
            {
                read = queries.TypeValue();
            }

            return new CallRefusal(read, null, []);
        }

        if(!IsRefusable(callee, queries))
        {
            return null;
        }

        if(callee.Access is ICalleeAccess access)
        {
            if(access.IsConditional)
            {
                read = queries.Present(read);
            }

            if(callee.Name is string member)
            {
                return new CallRefusal(
                    read, member, queries.Offering(ReceiverType(access, queries), member, access.NamedReceiver is not null));
            }
        }

        return new CallRefusal(read, callee.Name, []);
    }

    private static bool IsRefusable(ICallee callee, ICallabilityQueries queries)
    {
        var read = callee.Value.Type;
        return !callee.IsPlaceholder
            && callee.NamedType is null
            && !queries.IsUnsettled(read)
            && queries.AnswersMembers(read)
            && !callee.IsReported
            && !IsCallable(read, queries);
    }

    private static IMistType ReceiverType(ICalleeAccess access, ICallabilityQueries queries)
    {
        if(access.NamedReceiver is IMistType named)
        {
            return named;
        }

        if(access.IsConditional)
        {
            return queries.Present(access.Receiver.Type);
        }

        return access.Receiver.Type;
    }
}