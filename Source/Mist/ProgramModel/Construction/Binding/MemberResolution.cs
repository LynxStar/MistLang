using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// What a name means on a type, for every caller that already knows which type to ask -- a
/// qualified <c>receiver.X</c>, a member named in an initializer block, and a property pattern's
/// subpattern. All go through the same lookup an unqualified name uses, so none of them can disagree
/// about what exists, what is inherited, or what is reachable.
/// <para>
/// The answer is returned unreduced, since a method group has no single type until a call decides
/// between its overloads, and the callers differ on which kinds they accept at all.
/// </para>
/// </summary>
internal static class MemberResolution
{
    internal readonly record struct MemberLookup(
        LookupResult Found, ConstructedType? Constructed, bool Reported);

    /// <param name="type">
    /// The type as written at the use site. Its construction is handed back because it supplies the
    /// arguments any answer has to be substituted against.
    /// </param>
    /// <param name="callSite">
    /// The scope the access was WRITTEN in, supplied only by callers for whom an extension member is
    /// a legitimate answer. Its absence is the whole of the rule that an initializer target and a
    /// property pattern do not widen to extensions: they call through
    /// <see cref="ResolveStorage"/>, which passes nothing, so <see cref="MemberRouting"/> never asks for one.
    /// </param>
    public static MemberLookup Resolve(
        IMistType type,
        string memberName,
        MemberVisibility visibility,
        SyntaxNode node,
        BuilderContext context,
        Scope? callSite = null,
        bool allowExtensionProperties = false,
        bool reportMissing = true)
    {
        return Lookup(MemberRouting.Resolve(
            Request(type, memberName, visibility, node, callSite is not null, allowExtensionProperties, reportMissing),
            new MemberSteps(type, memberName, visibility, node, context, callSite),
            TypeReading.Instance,
            MemberFacts.Instance));
    }

    public static MemberLookup ResolveExtensionMethods(
        IMistType type, string memberName, MemberVisibility visibility, BuilderContext context, Scope callSite)
    {
        return Lookup(MemberRouting.ExtensionMethods(
            type, new ExtensionSteps(type, memberName, visibility, context, callSite), TypeReading.Instance));
    }

    // A refinement is a nominal SUBTYPE of what it refines, so its members are that type's. The
    // predicate says which VALUES the type admits, never which members they answer to. An alias
    // named in expression position, `Task.Yield()`, is likewise its aliased type's, and a slot's
    // value, which a read such as `arr.Length` is typed by, is its domain's.
    internal static IMistType Answering(IMistType type)
    {
        return MemberRouting.Answering(type, TypeReading.Instance);
    }

    internal readonly record struct StorageLookup(IMistType? Type, LookupResult Found)
    {
        public bool Reported { get; init; }
    }

    /// <summary>
    /// The type of a field or property reached on an instance of <paramref name="type"/>, for the two
    /// callers that want storage and nothing else: an initializer block assigns to it and a property
    /// pattern matches against it, so neither has any use for a method group or a nested type.
    /// <para>
    /// <see cref="StorageLookup.Found"/> comes back alongside because a null type conflates two
    /// outcomes the callers must separate -- a name that resolved to something unusable, which each
    /// reports in its own words, and one <see cref="Resolve"/> has already reported on.
    /// </para>
    /// </summary>
    public static StorageLookup ResolveStorage(
        IMistType type, string memberName, SyntaxNode node, Scope boundIn, BuilderContext context)
    {
        const MemberVisibility visibility = MemberVisibility.InstanceAndStatic;
        var answer = MemberRouting.ResolveStorage(
            Request(type, memberName, visibility, node, hasCallSite: false, allowsProperties: false, reportsMissing: true),
            new StorageSteps(type, memberName, visibility, node, boundIn, context),
            TypeReading.Instance,
            MemberFacts.Instance);
        return new StorageLookup(answer.Type, answer.Found) { Reported = answer.IsReported };
    }

    internal static string StorageName(LookupResult found, string written)
    {
        return MemberRouting.StorageName(found, written, MemberFacts.Instance);
    }

    internal static SequenceValue Describe(AmbiguousResult ambiguous)
    {
        return new SequenceValue(SlotKind.Symbol, [.. AmbiguousMembers.Describe(ambiguous, CandidateReading.Instance, TypeReading.Instance)
            .Select(symbol => new SymbolValue(symbol.Identity, symbol.Spelling))]);
    }

    public static bool AnswersMembers(IMistType type)
    {
        return MemberRouting.AnswersMembers(type, TypeReading.Instance, MemberFacts.Instance);
    }

    private static MemberRequest Request(
        IMistType type, string memberName, MemberVisibility visibility, SyntaxNode node,
        bool hasCallSite, bool allowsProperties, bool reportsMissing)
    {
        return new MemberRequest(
            type, memberName, node,
            visibility is MemberVisibility.InstanceOnly or MemberVisibility.InstanceAndStatic,
            visibility is MemberVisibility.StaticOnly or MemberVisibility.InstanceAndStatic,
            hasCallSite, allowsProperties, reportsMissing);
    }

    private static MemberLookup Lookup(MemberAnswer answer)
    {
        return new MemberLookup(answer.Found, (ConstructedType?)answer.Constructed, answer.IsReported);
    }
}