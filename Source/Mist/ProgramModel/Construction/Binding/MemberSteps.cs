using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal class ExtensionSteps(
    IMistType type, string memberName, MemberVisibility visibility, BuilderContext context, Scope? callSite) : IExtensionSteps
{
    protected IMistType Written { get; } = type;

    protected string MemberName { get; } = memberName;

    protected MemberVisibility Visibility { get; } = visibility;

    protected BuilderContext Context { get; } = context;

    protected Scope? CallSite { get; } = callSite;

    public LookupResult Extensions(bool allowsProperties)
    {
        return ExtensionLookup.Find(Written, MemberName, Visibility, CallSite!, allowsProperties, Context.ProgramModel);
    }
}

internal class MemberSteps(
    IMistType type, string memberName, MemberVisibility visibility, SyntaxNode node, BuilderContext context, Scope? callSite)
    : ExtensionSteps(type, memberName, visibility, context, callSite), IMemberSteps
{
    protected SyntaxNode Node { get; } = node;

    public LookupResult Declared(IMistType receiver)
    {
        return TypeMemberLookup.Find((MistType)receiver, LookupRequest.Member(MemberName, Visibility, Node));
    }

    public IReadOnlyList<IMethod>? Methods(LookupResult found)
    {
        return (found as MethodGroupResult)?.Methods;
    }

    public bool IsClosedWithUnknown(IConstructedType receiver)
    {
        return UnknownViews.IsClosedWithUnknown(receiver);
    }

    public VisibleMembers VisibleDeclared(LookupResult found, IConstructedType receiver)
    {
        var visible = UnknownViews.Filter((MethodGroupResult)found, (ConstructedType)receiver, Context, out var hidden);
        return new VisibleMembers(visible, hidden);
    }

    public VisibleMembers VisibleExtensions(LookupResult found)
    {
        var visible = UnknownViews.FilterExtensions((MethodGroupResult)found, Context, out var hidden);
        return new VisibleMembers(visible, hidden);
    }

    public IReadOnlyList<IMethod> Reachable(LookupResult found)
    {
        return ReceiverAccess.Reachable(((MethodGroupResult)found).Methods, method => method.Modifiers, Written, CallSite!);
    }

    public LookupResult Regroup(LookupResult found, IReadOnlyList<IMethod> methods)
    {
        return new MethodGroupResult(methods as IReadOnlyList<Method> ?? [.. methods.Cast<Method>()], ((MethodGroupResult)found).Paths);
    }

    public LookupResult? Projected(IConstructedType? receiver, IMistType declaring)
    {
        return SpreadProjection.Find((ConstructedType?)receiver, (MistType)declaring, MemberName, Context);
    }

    public IReadOnlyList<IMethod> UniversalToString()
    {
        return ExtensionLookup.FindUniversalToString(CallSite!, Context.ProgramModel).Methods;
    }

    public void ReportHidden(HiddenMember hidden, IMistType receiver)
    {
        UnknownViews.Report(hidden, receiver, Node, Context);
    }

    public void ReportMissing(IMistType declaring, IMistType receiver, SourceSpan span)
    {
        ProjectedWithholding.Report(Context.Diagnostics, ProgramModelDiagnostics.UnresolvedMember, Node, span,
            ProjectedWithholding.Frames(declaring, MemberName), DiagnosticSnapshot.Type(receiver), new NameValue(MemberName));
    }

    public void ReportAmbiguous(AmbiguousResult ambiguous, IMistType receiver)
    {
        Context.Diagnostics.ReportAtNodeTyped(
            ProgramModelDiagnostics.AmbiguousMember, Node, null,
            DiagnosticSnapshot.Type(receiver), new NameValue(MemberName), MemberResolution.Describe(ambiguous));
    }
}

internal sealed class StorageSteps(
    IMistType type, string memberName, MemberVisibility visibility, SyntaxNode node, Scope boundIn, BuilderContext context)
    : MemberSteps(type, memberName, visibility, node, context, callSite: null), IStorageSteps
{
    private TypeInterner Interner => Context.ProgramModel.TypeInterner;

    public IClosingSubstitution ClosingOf(LookupResult found, IConstructedType? receiver)
    {
        return TypeSubstitution.ForMember((ConstructedType?)receiver, found, Interner, Written);
    }

    public void Record(LookupResult found, IClosingSubstitution closing)
    {
        Context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(found, (TypeSubstitution)closing, Node, boundIn);
    }

    public IMistType Apply(IClosingSubstitution closing, IMistType stored)
    {
        return ((TypeSubstitution)closing).Apply(stored, Interner);
    }

    public IMistType Lift(LookupResult found, IMistType closed)
    {
        return ClrInboundLifting.Close(found, closed, Context.Resolver.LookupWellKnown(WellKnownTypes.Void), Interner);
    }
}