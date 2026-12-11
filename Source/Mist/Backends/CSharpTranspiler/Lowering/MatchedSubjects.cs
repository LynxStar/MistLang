using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class MatchedSubjects(Dictionary<PropertyPattern, IMistType> matched)
{
    private readonly HashSet<ConjunctionPattern> visited = new(ReferenceEqualityComparer.Instance);

    public void Record(ConjunctionPattern conjunction)
    {
        if(!visited.Contains(conjunction))
        {
            _ = Record(conjunction, conjunction.NarrowedType, null);
        }
    }

    // C# uses the type named by the earlier test even when Mist keeps a more specific type.
    private IMistType? Record(Pattern pattern, IMistType held, IMistType? subject)
    {
        switch(pattern)
        {
            case ConjunctionPattern conjunction:
                _ = visited.Add(conjunction);
                var outsideCopy = subject;
                var onCopy = false;

                foreach(var operand in conjunction.Operands)
                {
                    // A struct conversion tests the remaining operands on a separate value.
                    if(!onCopy && AncestorPatterns.Tested(operand, held) is { } ancestor)
                    {
                        held = ancestor.Closing;
                        onCopy = true;
                    }

                    subject = Record(operand, held, subject);

                    if(!onCopy)
                    {
                        outsideCopy = subject;
                    }
                }

                return outsideCopy;

            case DisjunctionPattern disjunction when subject is not null:
                foreach(var operand in disjunction.Operands)
                {
                    _ = Record(operand, held, subject);
                }

                break;

            case NegatedPattern negated when subject is not null:
                _ = Record(negated.Operand, held, subject);
                break;

            case TypeTestPattern { TestsAbsence: false } test:
                return test.NarrowedType;

            case PropertyPattern { TypeTest: { TestsAbsence: false } test }:
                return test.NarrowedType;

            case PropertyPattern { TypeTest: null } property when subject is not null:
                matched[property] = subject;
                break;
        }

        return subject;
    }
}