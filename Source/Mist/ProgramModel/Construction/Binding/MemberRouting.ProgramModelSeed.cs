using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct MemberRequest
{
    public IMistType Type { get; }
    public string Name { get; }
    public SyntaxNode Node { get; }
    public bool AdmitsInstance { get; }
    public bool AdmitsStatic { get; }
    public bool HasCallSite { get; }
    public bool AllowsProperties { get; }
    public bool ReportsMissing { get; }

    public MemberRequest(
        IMistType written, string name, SyntaxNode node, bool admitsInstance, bool admitsStatic,
        bool hasCallSite, bool allowsProperties, bool reportsMissing)
    {
        Type = written;
        Name = name;
        Node = node;
        AdmitsInstance = admitsInstance;
        AdmitsStatic = admitsStatic;
        HasCallSite = hasCallSite;
        AllowsProperties = allowsProperties;
        ReportsMissing = reportsMissing;
    }
}

internal readonly struct VisibleMembers
{
    public LookupResult? Found { get; }
    public HiddenMember? Hidden { get; }

    public VisibleMembers(LookupResult? found, HiddenMember? hidden)
    {
        Found = found;
        Hidden = hidden;
    }
}

internal readonly struct StorageAnswer
{
    public IMistType? Type { get; }
    public LookupResult Found { get; }
    public bool IsReported { get; }

    public StorageAnswer(IMistType? stored, LookupResult found, bool isReported)
    {
        Type = stored;
        Found = found;
        IsReported = isReported;
    }
}

internal interface IMemberFacts
{
    bool IsModelType(IMistType subject);
    bool IsError(IMistType subject);
    bool IsNotProjected(IMistType subject);
    bool IsRejectedNewtype(IMistType subject);
    bool IsTupleNewtype(IMistType subject);
    bool IsInMist(IMistType subject);
    bool IsParameterlessToString(IMethod method);
}

internal interface IExtensionSteps
{
    LookupResult Extensions(bool allowsProperties);
}

internal interface IMemberSteps : IExtensionSteps
{
    LookupResult Declared(IMistType receiver);
    IReadOnlyList<IMethod>? Methods(LookupResult found);
    bool IsClosedWithUnknown(IConstructedType receiver);
    VisibleMembers VisibleDeclared(LookupResult found, IConstructedType receiver);
    VisibleMembers VisibleExtensions(LookupResult found);
    IReadOnlyList<IMethod> Reachable(LookupResult found);
    LookupResult Regroup(LookupResult found, IReadOnlyList<IMethod> methods);
    LookupResult? Projected(IConstructedType? receiver, IMistType declaring);
    IReadOnlyList<IMethod> UniversalToString();
    void ReportHidden(HiddenMember hidden, IMistType receiver);
    void ReportMissing(IMistType declaring, IMistType receiver, SourceSpan span);
    void ReportAmbiguous(AmbiguousResult ambiguous, IMistType receiver);
}

internal interface IStorageSteps : IMemberSteps
{
    IClosingSubstitution ClosingOf(LookupResult found, IConstructedType? receiver);
    void Record(LookupResult found, IClosingSubstitution closing);
    IMistType Apply(IClosingSubstitution closing, IMistType stored);
    IMistType Lift(LookupResult found, IMistType closed);
}

internal static class MemberRouting
{
    public static MemberAnswer Resolve(MemberRequest request, IMemberSteps steps, ITypeReading reading, IMemberFacts facts)
    {
        var receiver = Answering(request.Type, reading);
        var declaring = receiver;
        IConstructedType? constructed = null;
        var viewed = false;
        if(receiver is IConstructedType closed)
        {
            constructed = closed;
            declaring = closed.Definition;
        }

        if(!facts.IsModelType(declaring))
        {
            return new MemberAnswer(new NotFoundResult(), null, false);
        }

        var found = steps.Declared(receiver);
        HiddenMember? hidden = null;
        if(constructed is IConstructedType view && steps.IsClosedWithUnknown(view))
        {
            viewed = true;
            if(steps.Methods(found) is not null)
            {
                var visible = steps.VisibleDeclared(found, view);
                hidden = visible.Hidden;
                found = visible.Found ?? new NotFoundResult();
            }
        }

        if(request.HasCallSite && steps.Methods(found) is IReadOnlyList<IMethod> written)
        {
            found = Reached(found, written, steps);
        }

        // A projection is the declaring type's own, so it beats an extension. A member written under its name beats it.
        if(found is NotFoundResult)
        {
            found = steps.Projected(constructed, declaring) ?? found;
        }

        if(found is NotFoundResult && request.HasCallSite)
        {
            found = steps.Extensions(request.AllowsProperties);
            if(viewed && steps.Methods(found) is not null)
            {
                var visible = steps.VisibleExtensions(found);
                hidden ??= visible.Hidden;
                found = visible.Found ?? new NotFoundResult();
            }
        }
        else if(request.HasCallSite && request.AdmitsInstance && request.Name == "ToString"
            && steps.Methods(found) is IReadOnlyList<IMethod> own && !HasParameterlessToString(own, facts))
        {
            found = WithUniversal(found, own, steps);
        }

        var reported = !IsSilentMiss(found, declaring, request, facts)
            && Report(found, declaring, receiver, hidden, request.Node, steps, reading, facts);
        return new MemberAnswer(found, constructed, reported);
    }

    public static MemberAnswer ExtensionMethods(IMistType written, IExtensionSteps steps, ITypeReading reading)
    {
        var found = steps.Extensions(false);
        if(Answering(written, reading) is IConstructedType constructed)
        {
            return new MemberAnswer(found, constructed, false);
        }

        return new MemberAnswer(found, null, false);
    }

    public static StorageAnswer ResolveStorage(MemberRequest request, IStorageSteps steps, ITypeReading reading, IMemberFacts facts)
    {
        var answer = Resolve(request, steps, reading, facts);
        var found = answer.Found;
        if(InstanceStorage(found) is IMistType stored)
        {
            var closing = steps.ClosingOf(found, answer.Constructed);
            steps.Record(found, closing);
            return new StorageAnswer(steps.Lift(found, steps.Apply(closing, stored)), found, answer.IsReported);
        }

        return new StorageAnswer(null, found, answer.IsReported);
    }

    public static IMistType Answering(IMistType written, ITypeReading reading)
    {
        var subject = written;
        if(written is ITypeAlias alias)
        {
            subject = alias.AliasedType ?? written;
        }

        if(subject is IRefinedType refined)
        {
            return refined.BaseType;
        }

        var form = reading.FormOf(subject);
        if(form is TypeForm.Value or TypeForm.Pack or TypeForm.Captured
            or TypeForm.UnknownValue or TypeForm.Refinement)
        {
            return reading.DomainOf(subject);
        }

        return subject;
    }

    public static bool AnswersMembers(IMistType subject, ITypeReading reading, IMemberFacts facts)
    {
        return !facts.IsError(subject) && reading.FormOf(subject) != TypeForm.Unknown
            && !facts.IsNotProjected(subject) && !facts.IsRejectedNewtype(subject);
    }

    public static string StorageName(LookupResult found, string written, IMemberFacts facts)
    {
        if(found is FieldResult held && facts.IsTupleNewtype(held.DeclaringType))
        {
            return held.Declared.Name;
        }

        return written;
    }

    private static LookupResult Reached(LookupResult found, IReadOnlyList<IMethod> written, IMemberSteps steps)
    {
        var reachable = steps.Reachable(found);
        if(reachable.Count == written.Count && reachable.Count > 0)
        {
            return found;
        }

        if(reachable.Count > 0)
        {
            return steps.Regroup(found, reachable);
        }

        if(steps.Methods(steps.Extensions(false)) is IReadOnlyList<IMethod> added && added.Count > 0)
        {
            return new NotFoundResult();
        }

        return found;
    }

    private static bool HasParameterlessToString(IReadOnlyList<IMethod> methods, IMemberFacts facts)
    {
        for(var i = 0; i < methods.Count; i++)
        {
            if(facts.IsParameterlessToString(methods[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static LookupResult WithUniversal(LookupResult found, IReadOnlyList<IMethod> own, IMemberSteps steps)
    {
        var universal = steps.UniversalToString();
        if(universal.Count == 0)
        {
            return found;
        }

        var methods = new List<IMethod>(own.Count + universal.Count);
        methods.AddRange(own);
        methods.AddRange(universal);
        return steps.Regroup(found, methods);
    }

    private static IMistType? InstanceStorage(LookupResult found)
    {
        if(found is FieldResult held && !held.Declared.Modifiers.IsStatic)
        {
            return held.Declared.Type;
        }

        if(found is PropertyResult read && !read.Declared.Modifiers.IsStatic)
        {
            return read.Declared.Type;
        }

        return null;
    }

    private static bool IsSilentMiss(LookupResult found, IMistType declaring, MemberRequest request, IMemberFacts facts)
    {
        return found is NotFoundResult
            && (!request.ReportsMissing
                || (request.Name == "Clone" && request.AdmitsInstance && !request.AdmitsStatic && facts.IsInMist(declaring)));
    }

    private static bool Report(
        LookupResult found, IMistType declaring, IMistType receiver, HiddenMember? hidden, SyntaxNode node,
        IMemberSteps steps, ITypeReading reading, IMemberFacts facts)
    {
        if(!AnswersMembers(declaring, reading, facts))
        {
            return false;
        }

        if(found is NotFoundResult)
        {
            if(hidden is HiddenMember refused)
            {
                steps.ReportHidden(refused, receiver);
            }
            else
            {
                steps.ReportMissing(declaring, receiver, MissingSpan(node));
            }

            return true;
        }

        if(found is AmbiguousResult ambiguous)
        {
            steps.ReportAmbiguous(ambiguous, receiver);
            return true;
        }

        return false;
    }

    private static SourceSpan MissingSpan(SyntaxNode node)
    {
        if(node is GenericTypeMemberAccessExpressionPrimaryNode access && !access.Nested.IsDefaultOrEmpty)
        {
            return access.Member.Span;
        }

        if(node is GenericTypeMethodCallExpressionPrimaryNode call && !call.Nested.IsDefaultOrEmpty)
        {
            return call.Member.Span;
        }

        return node.Span;
    }
}