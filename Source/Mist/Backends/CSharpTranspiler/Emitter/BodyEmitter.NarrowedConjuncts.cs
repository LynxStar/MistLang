using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Under <c>not</c> and <c>or</c> each conjunct is a C# test of its own, and one that C# can write only against the type an
/// earlier conjunct established, such as a member the subject does not declare, needs the conjunction kept as one pattern.
/// </summary>
internal static partial class BodyEmitter
{
    internal static bool ReadsNarrowedType(Pattern pattern, IMistType? subject)
    {
        return (OptionalPatternSubject(subject) ?? subject) is { } held && pattern switch
        {
            PropertyPattern { TypeTest: null } property => !NamesItsReceiver(property, subject) && property.Subpatterns.Any(member => PatternCalls.TestsOrBinds(member.Pattern) && !Declares(held, member.Member)),
            ComparisonPattern comparison => !SameLocationType(held, comparison.NarrowedType) && !SameLocationType(comparison.Bound.Type, comparison.NarrowedType),
            RegexPattern or ListPattern => !SameLocationType(held, pattern.NarrowedType),
            TuplePattern => !SameLocationType(held, pattern.NarrowedType) && BooleanPatternConditions.ContainsCondition(pattern),
            NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(pattern).Any(part => ReadsNarrowedType(part, held)),
            _ => false,
        };
    }

    private static bool NamesItsReceiver(PropertyPattern property, IMistType? subject)
    {
        return UnknownClosings.ReadsMembers(property) || (SlotBases.NarrowedSubject(property) is { } narrowed
            && (SlotBases.Answered(narrowed) ?? SlotBases.Answered(OptionalPatternSubject(subject) ?? subject)) is not null);
    }

    private static bool Declares(IMistType subject, LookupResult member)
    {
        var declaring = member switch
        {
            FieldResult field => field.DeclaringType,
            PropertyResult property => property.DeclaringType,
            _ => null,
        };
        return declaring is null || (Definition(subject) is MistType held && Definition(declaring) is var owner
            && (ReferenceEquals(held, owner) || (owner is MemberType ancestor && Ancestry.PathTo(held, ancestor) is not null)));
    }

    private static IMistType Definition(IMistType type)
    {
        return Ancestry.Unwrap(type) is ConstructedType constructed ? constructed.Definition : Ancestry.Unwrap(type);
    }
}