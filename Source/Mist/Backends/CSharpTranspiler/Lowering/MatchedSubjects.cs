using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class MatchedSubjects(Dictionary<Pattern, IMistType> matched, HashSet<MemberType> asked)
{
    public void Record(Pattern pattern, IMistType held)
    {
        _ = Record(pattern, held, null, held, inGuard: false);
    }

    // C# carries narrowing to the next conjunct, while a converted struct is matched in a separate guard.
    private IMistType? Record(Pattern pattern, IMistType held, IMistType? subject, IMistType? comparisonSubject, bool inGuard)
    {
        var directCopy = AncestorPatterns.Tested(pattern, held);
        if(directCopy is not null)
        {
            AskForCopy(directCopy);
            held = directCopy.Closing;
            comparisonSubject = held;
        }

        if(!inGuard && pattern is DisjunctionPattern or NegatedPattern && BooleanPatternConditions.Requires(pattern, held, comparisonSubject))
        {
            inGuard = true;

            if(subject is not null)
            {
                matched[pattern] = subject;
            }
        }

        switch(pattern)
        {
            case ConjunctionPattern conjunction:
                var outsideCopy = subject;
                var onCopy = false;

                foreach(var operand in conjunction.Operands)
                {
                    if(!onCopy && AncestorPatterns.Tested(operand, held) is { } ancestor)
                    {
                        AskForCopy(ancestor);
                        held = ancestor.Closing;
                        comparisonSubject = held;
                        onCopy = true;
                    }

                    subject = inGuard ? subject : BodyEmitter.Restated(conjunction, operand) ?? subject;
                    subject = Record(operand, held, subject, comparisonSubject, inGuard && !onCopy);

                    if(!onCopy)
                    {
                        outsideCopy = subject;
                    }
                }

                return outsideCopy;

            case DisjunctionPattern disjunction:
                var branches = disjunction.Operands.Select(operand => Record(operand, held, subject, comparisonSubject, inGuard) ?? held).ToList();
                return inGuard ? subject : Common(branches) ?? subject;

            case NegatedPattern negated:
                _ = Record(negated.Operand, held, subject, comparisonSubject, inGuard);
                break;

            case TypeTestPattern { TestsAbsence: false } test:
                if(test.Refinement is { } refinement)
                {
                    Record(refinement, test.NarrowedType);
                }

                return directCopy is null ? test.NarrowedType : subject;

            case PropertyPattern property:
                foreach(var member in property.Subpatterns)
                {
                    Record(member.Pattern, member.MemberType);
                }

                if(property.TypeTest is { } typeTest)
                {
                    _ = Record(typeTest, held, subject, comparisonSubject, inGuard);
                    return !typeTest.TestsAbsence && directCopy is null ? typeTest.NarrowedType : subject;
                }

                if(subject is not null)
                {
                    matched[property] = inGuard && (Nominal(subject) is not null || Nominal(property.NarrowedType) is not null)
                        && !BaseMembers.PatternCanReadFrom(Definition(subject), property)
                        ? property.NarrowedType
                        : subject;
                }

                if(!inGuard && OptionalUnion.InnerType(BodyEmitter.Unaliased(TypeNameEmitter.Closed(subject ?? held))) is { } present)
                {
                    return present;
                }

                break;

            case TuplePattern tuple when BodyEmitter.Unaliased(TypeNameEmitter.Closed(tuple.TestedType ?? held)) is ITupleType tupleType
                && tupleType.ElementTypes.Count == tuple.Elements.Count:
                for(var i = 0; i < tuple.Elements.Count; i++)
                {
                    _ = Record(tuple.Elements[i], tupleType.ElementTypes[i], null, null, inGuard: false);
                }

                break;

            case ListPattern list:
                if(subject is not null)
                {
                    matched[list] = subject;
                }

                foreach(var element in list.Elements)
                {
                    if(element is { Subpattern: { } nested, ScrutineeType: { } elementType })
                    {
                        _ = Record(nested, elementType, null, null, inGuard: false);
                    }
                }

                break;
        }

        return subject;
    }

    private void AskForCopy(AncestorTest ancestor)
    {
        if(Nominal(ancestor.Held) is not null && Nominal(ancestor.Closing) is { Definition: MemberType basis })
        {
            _ = asked.Add(basis);
        }
    }

    private static IMistType? Common(IReadOnlyList<IMistType> branches)
    {
        return branches.FirstOrDefault(candidate => branches.All(branch => Reaches(branch, candidate)));
    }

    private static bool Reaches(IMistType branch, IMistType candidate)
    {
        var target = Nominal(candidate);
        branch = BodyEmitter.Unaliased(TypeNameEmitter.Closed(branch));

        while(true)
        {
            if(ReferenceEquals(branch, candidate) || ConversionRelation.IsIdentity(branch, candidate)
                || (target is not null && branch is ConstructedType carrier
                    && ReferenceEquals(carrier.Definition, target.Definition) && SlotBases.Spelled(carrier) == SlotBases.Spelled(target)))
            {
                return true;
            }

            var construction = branch as ConstructedType;
            if(Nominal(branch) is not null || (construction?.Definition ?? branch) is not ClassType { BaseType: { } parent })
            {
                return false;
            }

            branch = TypeSubstitution.ForReceiver(construction).Apply(parent, interner: null);
        }
    }

    private static ConstructedType? Nominal(IMistType type)
    {
        return SlotBases.Asked(type) is { Definition: MemberType definition } closing
            && !definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted) ? closing : null;
    }

    private static IMistType Definition(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return (closed as ConstructedType)?.Definition ?? closed;
    }
}