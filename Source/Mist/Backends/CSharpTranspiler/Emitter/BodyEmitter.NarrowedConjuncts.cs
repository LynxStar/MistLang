using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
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
            PropertyPattern { TypeTest: null } property => !NamesItsReceiver(property, subject) && ReadsUndeclared(property, held),
            ComparisonPattern comparison => !SameLocationType(held, comparison.NarrowedType) && !SameLocationType(comparison.Bound.Type, comparison.NarrowedType),
            RegexPattern or ListPattern => !SameLocationType(held, pattern.NarrowedType),
            TuplePattern => !SameLocationType(held, pattern.NarrowedType) && BooleanPatternConditions.ContainsCondition(pattern),
            NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(pattern).Any(part => ReadsNarrowedType(part, held)),
            _ => false,
        };
    }

    /// <summary>
    /// The type C# has to be told again before an operand. Mist keeps the narrowest type a conjunction has proved, so a test
    /// for an ancestor leaves the members of the subject readable after it, while C# goes on with the type tested last.
    /// </summary>
    internal static IMistType? Restated(ConjunctionPattern conjunction, Pattern operand)
    {
        IMistType? held = null;

        foreach(var each in conjunction.Operands)
        {
            var restated = held is null ? null : Restated(held, each);
            if(ReferenceEquals(each, operand))
            {
                return restated;
            }

            held = TestedLast(each) ?? restated ?? held;
        }

        return null;
    }

    private static IMistType? Restated(IMistType held, Pattern operand)
    {
        return Input(operand) is { } input && (OptionalUnion.InnerType(input) ?? input) is var narrower
            && Definition(narrower) is ClassType or AbstractType && !ConversionRelation.IsWithin(held, narrower)
            && !DynamicOperands.Spells(narrower) && ReadsBeyond(operand, held) && !CastsItsReceiver(operand, held, narrower)
                ? narrower
                : null;
    }

    // A guard over a nominal base names the type each of its property tests reads from.
    private static bool CastsItsReceiver(Pattern operand, IMistType held, IMistType narrower)
    {
        return operand is NegatedPattern or DisjunctionPattern && BooleanPatternConditions.Requires(operand, narrower, narrower)
            && (SlotBases.Asked(narrower) ?? SlotBases.Asked(held)) is not null;
    }

    private static IMistType? TestedLast(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern or PropertyPattern { TypeTest: not null } => pattern.NarrowedType,
            ConjunctionPattern conjunction => conjunction.Operands.Select(TestedLast).LastOrDefault(type => type is not null),
            _ => null,
        };
    }

    private static IMistType? Input(Pattern operand)
    {
        return operand switch
        {
            PropertyPattern { TypeTest: null } or CatchAllPattern or NegatedPattern or ListPattern => operand.NarrowedType,
            ConjunctionPattern or DisjunctionPattern => Parts(operand).Select(Input).FirstOrDefault(type => type is not null),
            _ => null,
        };
    }

    private static bool ReadsBeyond(Pattern operand, IMistType held)
    {
        return operand switch
        {
            CatchAllPattern caught => caught.Binding is not null,
            ListPattern list => !SameLocationType(held, list.NarrowedType),
            PropertyPattern { TypeTest: null } property => ReadsUndeclared(property, held),
            NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(operand).Any(part => ReadsBeyond(part, held)),
            _ => false,
        };
    }

    private static bool ReadsUndeclared(PropertyPattern property, IMistType held)
    {
        return property.Subpatterns.Any(member => PatternCalls.TestsOrBinds(member.Pattern) && !Declares(held, member.Member));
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