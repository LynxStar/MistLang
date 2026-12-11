using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class MatchedSubjects
{
    public static void Record(ConjunctionPattern conjunction, Dictionary<PropertyPattern, IMistType> matched)
    {
        Record(conjunction, null, matched);
    }

    // C# uses the type named by the earlier test even when Mist keeps a more specific type.
    private static void Record(Pattern pattern, IMistType? subject, Dictionary<PropertyPattern, IMistType> matched)
    {
        switch(pattern)
        {
            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    Record(operand, subject, matched);
                    var test = operand as TypeTestPattern ?? (operand as PropertyPattern)?.TypeTest;

                    if(test is { TestsAbsence: false })
                    {
                        subject = test.NarrowedType;
                    }
                }

                break;

            case DisjunctionPattern disjunction when subject is not null:
                foreach(var operand in disjunction.Operands)
                {
                    Record(operand, subject, matched);
                }

                break;

            case NegatedPattern negated when subject is not null:
                Record(negated.Operand, subject, matched);
                break;

            case PropertyPattern { TypeTest: null } property when subject is not null:
                matched[property] = subject;
                break;
        }
    }
}