using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly record struct EnumerationMembers(Method? GetEnumerator, Method? MoveNext, Property? Current);

/// <summary>
/// The element is read from the ENUMERABLE CONFORMANCE rather than from a conventionally named
/// <c>GetEnumerator</c>, so it is whatever <c>Standard.IEnumerable</c> was closed with and a type that
/// merely has a method of that name is not mistaken for a sequence. An array answers separately, being a
/// construction of <c>Standard.Array</c> rather than a declared conformance.
/// </summary>
internal static class EnumerableElement
{
    public static IMistType? Of(IMistType collection)
    {
        return SequenceElements.Of(collection, SequenceClosing.Unclosed, SequenceFacts.Instance);
    }

    /// <summary>
    /// Asked by the loop alone. A flags enum can be looped over without being a sequence, and answering for one in
    /// <see cref="Of"/> would hand a lone flag whole to a <c>params</c> array.
    /// </summary>
    public static IMistType? OfLoop(IMistType collection)
    {
        return SequenceElements.OfLoop(collection, SequenceClosing.Unclosed, SequenceFacts.Instance);
    }

    public static EnumType? FlagsOf(IMistType collection)
    {
        return (EnumType?)SequenceElements.FlagsOf(collection, SequenceFacts.Instance);
    }

    public static IMistType? FromClr(IMistType collection, BuilderContext context)
    {
        return SequenceElements.Bound(collection, SequenceClosing.Unclosed, SequenceFacts.Instance, new SequenceLifting(context));
    }

    public static EnumerationMembers Members(IMistType collection, SyntaxNode node, Scope scope, BuilderContext context)
    {
        return LoopMembers.Of(collection, new LoopSteps(node, scope, context)) is { } members
            ? new EnumerationMembers((Method?)members.GetEnumerator, (Method?)members.MoveNext, (Property?)members.Current)
            : default;
    }
}