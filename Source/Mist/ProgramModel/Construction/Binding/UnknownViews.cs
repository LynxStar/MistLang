using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The binders' entry to <see cref="UnknownViewRules"/>, which decides what a receiver closed with
/// <c>unknown</c> may still reach.
/// </summary>
internal static class UnknownViews
{
    private static readonly UnknownViewRules Rules = new(TypeWalkAdapter.Search, Ancestry.Unwrap);

    public static bool IsClosedWithUnknown(IMistType receiverType)
    {
        return Rules.IsClosedWithUnknown(receiverType);
    }

    public static MethodGroupResult? Filter(
        MethodGroupResult group, ConstructedType receiver, BuilderContext context, out HiddenMember? hidden)
    {
        var selection = Rules.Declared(new UnknownViewGroup(group, receiver, context));
        hidden = selection.Hidden;

        if(selection.Kept.Count == 0)
        {
            return null;
        }

        return selection.IsUnchanged ? group : new MethodGroupResult(At(group.Methods, selection.Kept), group.Paths);
    }

    public static MethodGroupResult? FilterExtensions(MethodGroupResult group, BuilderContext context, out HiddenMember? hidden)
    {
        var selection = Rules.Extensions(new UnknownViewGroup(group, null, context));
        hidden = selection.Hidden;

        return selection.Kept.Count == 0 ? null : new MethodGroupResult(
            At(group.Methods, selection.Kept),
            group.Paths,
            group.LessSpecific is { } lessSpecific ? At(lessSpecific, selection.LessSpecific) : null,
            group.Encloser,
            group.IsWithinEncloser);
    }

    public static HiddenMember? Hidden(LookupResult found, StorageAccess access, ConstructedType receiver, BuilderContext context)
    {
        return Rules.Accessed(found, access.HasFlag(StorageAccess.Read), access.HasFlag(StorageAccess.Write), () => Reached(found, receiver, context));
    }

    public static HiddenMember? Hidden(Indexer indexer, StorageAccess access, TypeSubstitution substitution, BuilderContext context)
    {
        return Rules.Element(
            new UnknownViewMember(indexer, substitution, context), access.HasFlag(StorageAccess.Read), access.HasFlag(StorageAccess.Write));
    }

    public static HiddenAssignment? HiddenWrite(Expression target, BuilderContext context)
    {
        return Rules.Assigned(new UnknownViewTarget(target, context));
    }

    public static HiddenMember? HiddenElement(IMistType receiverType)
    {
        return Rules.IntrinsicElement(receiverType);
    }

    internal static UnknownViewMember Reached(LookupResult found, ConstructedType receiver, BuilderContext context)
    {
        object member = found is FieldResult field ? field.Field : ((PropertyResult)found).Property;
        return new UnknownViewMember(member, TypeSubstitution.ForMember(receiver, found, context.ProgramModel.TypeInterner), context);
    }

    public static void Report(HiddenMember hidden, IMistType receiverType, SyntaxNode node, BuilderContext context)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.UnknownViewHidesWriter, node, null, DiagnosticSnapshot.Type(receiverType), new NameValue(hidden.Name), new TextValue(hidden.Operation), new NameValue(hidden.Parameter.Name));
    }

    private static List<Method> At(IReadOnlyList<Method> methods, IReadOnlyList<int> kept)
    {
        return [.. kept.Select(index => methods[index])];
    }
}