using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitHeldUnionTest(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || pattern is NegatedPattern or DisjunctionPattern || !HeldUnions.Tests(pattern, matchedSubject))
        {
            return false;
        }

        var operands = Conjuncts(pattern).ToList();
        var first = operands.FindIndex(operand => HeldUnions.IsTest(operand, matchedSubject));
        if(first < 0)
        {
            return false;
        }

        foreach(var operand in operands.Take(first))
        {
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        var bound = TemporaryName();
        writer.Append($"var {bound}");
        var held = HeldUnions.Held(operands[first], bound);
        var tested = first == operands.Count - 1 ? operands[first]
            : new ConjunctionPattern(pattern.Node, pattern.NarrowedType, operands[first..]);
        using var subject = Subject(UnknownType.Instance);
        hoisted.Add(new HoistedTest(RenderPatternCondition(tested, held, diagnostics)));
        return true;
    }

    private static bool EmitEnteredUnion(TypeTestPattern test, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || HeldUnions.Entered(test, matchedSubject) is not { } parameter)
        {
            return false;
        }

        var value = TemporaryName();
        var entered = new CSharpWriter();
        var tests = new List<HoistedTest>();
        writer.Append($"var {value}");
        EmitBoundTypeTest(test, tests, entered, diagnostics);
        hoisted.Add(new HoistedTest($"{SlotReach.Read(parameter)}.Enter({value}) is {entered}"));
        hoisted.AddRange(tests);
        return true;
    }
}