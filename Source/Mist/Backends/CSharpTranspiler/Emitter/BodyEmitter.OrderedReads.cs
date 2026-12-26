using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A test no C# pattern can express is written beside the pattern, which C# matches whole first. A member written after
/// such a test, and whose read runs code, is therefore tested after it too, against the bound value. C# reads a member once
/// for all the arms of a switch only inside their patterns, so arms that read members keep theirs there and take their order
/// from <see cref="SwitchObservations"/> instead. A struct clause whose getter writes the struct is never split, because its
/// later members must see that write: an <c>is</c> tests it member by member on the value C# would have tested.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool keepsReads;

    private static ReadScope KeepReads(bool keeps)
    {
        return new ReadScope(keeps);
    }

    private static bool WaitsForTest(List<HoistedTest> hoisted, PropertySubpattern subpattern)
    {
        return !keepsReads && hoisted.Exists(test => !test.Binds) && (RunsGetter(subpattern) || RunsGetterWithin(subpattern.Pattern));
    }

    private static bool RunsGetterWithin(Pattern pattern)
    {
        return SlotBases.WithRefinements(pattern).Any(node => node switch
        {
            PropertyPattern property => property.Subpatterns.Any(member => PatternCalls.TestsOrBinds(member.Pattern) && RunsGetter(member)),
            ListPattern list => Evaluations.RunsCode(list),
            _ => false,
        });
    }

    private static ObservedStorage? EmitObservedSubject(SwitchExpression choice, PatternStorage? storage, bool live, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var arms = PackTuplePatterns.Reached(choice).ToArray();
        var needsReads = live
            ? RepeatsRead(arms) || RepeatsNarrowedWrite(arms.Select(arm => arm.Pattern), HeldType(choice, storage))
            : arms.Any(arm => ReadsAfterTest(arm.Pattern)) && !choice.Arms.Any(arm => WritesTestedCopy(arm.Pattern));
        if(!needsReads || PlanSwitchReads(choice, arms, storage, SwitchReadSite.Native) is not { } plan)
        {
            return null;
        }

        var subject = storage?.Location ?? TemporaryName();
        writer.Append("(");
        if(storage is null)
        {
            EmitScrutinee(choice.Scrutinee, RelationalPrecedence + 1, writer, diagnostics, tested: choice.Arms.Select(arm => arm.Pattern));
            writer.Append($" is var {subject} && ");
        }
        else if(storage.Selection is { } selection)
        {
            writer.Append($"{selection} && ");
        }

        writer.Append($"{plan.Reads.Declarations(subject)})");
        return new ObservedStorage(storage, subject, plan);
    }

    private static bool EmitOrderedStruct(IsPatternExpression test, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var type = test.Scrutinee.Type;
        if(test.Pattern is not PropertyPattern property || !TypeNameEmitter.IsValueKind(type) || IsBoxedStruct(type) || !SameLocationType(type, property.NarrowedType)
            || !WritesTestedCopy(property) || !ReadsAfterTest(property) || Evaluated(property).Count > 0 || LocateTestedSource([property], test.Scrutinee, diagnostics, []) is not { } storage)
        {
            return false;
        }

        var condition = RenderLocatedProperties(property, storage.Location, type, diagnostics);
        writer.Append(storage.Selection is null ? condition : $"({storage.Selection} && {condition})");
        return true;
    }

    private static bool ReadsAfterTest(Pattern pattern)
    {
        var tested = false;
        return visit(pattern);

        bool visit(Pattern part)
        {
            switch(part)
            {
                case PropertyPattern property:
                    foreach(var member in property.Subpatterns.Where(member => PatternCalls.TestsOrBinds(member.Pattern)))
                    {
                        if((tested && RunsGetter(member)) || visit(member.Pattern))
                        {
                            return true;
                        }

                        tested |= BooleanPatternConditions.ContainsCondition(member.Pattern, member.MemberType, member.MemberType);
                    }

                    return false;

                case ConjunctionPattern or TuplePattern or ListPattern:
                    return (tested && part is ListPattern && Evaluations.RunsCode(part)) || Parts(part).Any(visit);

                default:
                    var late = (tested && RunsGetterWithin(part)) || Parts(part).Any(ReadsAfterTest);
                    tested |= BooleanPatternConditions.ContainsCondition(part, part.NarrowedType, part.NarrowedType);
                    return late;
            }
        }
    }

    private sealed class ReadScope : IDisposable
    {
        private readonly bool previous = keepsReads;

        public ReadScope(bool keeps)
        {
            keepsReads |= keeps;
        }

        public void Dispose()
        {
            keepsReads = previous;
        }
    }
}