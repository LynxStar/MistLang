using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A test against a struct the value's own struct inherits (<see cref="AncestorPatterns"/>) holds the value at its own
/// type, null aside, and tests beside the pattern a copy converted as a value entering a place of the ancestor's closing
/// is (<see cref="EnteringBase"/>). The whole pattern is emitted against that closing, and so is every conjunct after
/// it, since the frontend narrows a conjunction's later operands. A test of that closing itself that binds and checks
/// nothing needs no copy, except in a switch arm (<see cref="ArmHead"/>), where C# would read the bare <c>{ }</c> as
/// matching every struct value and refuse each arm after it as unreachable. Tested apart, no such arm tells C# the switch is
/// exhaustive, and C# throws an unmatched value by boxing it, which a ref struct cannot be, so there the switch throws itself.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool armHead;

    internal static IDisposable ArmHead()
    {
        return new ArmScope();
    }

    private sealed class ArmScope : IDisposable
    {
        private readonly bool previous = armHead;

        public ArmScope()
        {
            armHead = true;
        }

        public void Dispose()
        {
            armHead = previous;
        }
    }

    private static bool LeavesRefStructUnmatched(SwitchExpression choice)
    {
        return RefStructs.Is(choice.Scrutinee.Type)
            && choice.Arms.Any(arm => Tests(arm.Pattern).Any(test => AncestorPatterns.Tested(test, choice.Scrutinee.Type) is not null));
    }

    internal static bool TestsAncestor(Pattern pattern)
    {
        return AncestorPatterns.Tested(pattern, matchedSubject) is not null;
    }

    private static bool EmitAncestorTest(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(AncestorPatterns.Tested(pattern, matchedSubject) is not { } ancestor)
        {
            return false;
        }

        if((hoisted is null || !armHead) && Unchecked(pattern, ancestor))
        {
            writer.Append("{ }");
            return true;
        }

        if(hoisted is null)
        {
            writer.Append("{ }");
            EmissionDiagnostics.Report(diagnostics, "ancestor struct test", TypeDisplay.Mist(ancestor.Test.NarrowedType), pattern.Node);
            return true;
        }

        var held = TemporaryName();
        string text;
        List<HoistedTest> nested;

        using(Subject(ancestor.Closing))
        {
            (text, nested) = RenderPattern(pattern, diagnostics);
        }

        writer.Append($"{{ }} {held}");
        hoisted.Add(new HoistedTest($"({Ancestral(ancestor.Held, ancestor.Closing, held)} is {text})"));
        hoisted.AddRange(nested);
        return true;
    }

    private static bool EmitAncestorConjunction(ConjunctionPattern conjunction, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var at = hoisted is null ? -1 : conjunction.Operands.ToList().FindIndex(TestsAncestor);

        if(at < 0 || at == conjunction.Operands.Count - 1)
        {
            return false;
        }

        var ancestor = AncestorPatterns.Tested(conjunction.Operands[at], matchedSubject)!;

        for(var i = 0; i < at; i++)
        {
            EmitPattern(conjunction.Operands[i], ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        var held = TemporaryName();
        var rest = new CSharpWriter();
        var nested = new List<HoistedTest>();
        var operands = conjunction.Operands.Skip(at).ToList();

        using(Subject(ancestor.Closing))
        using(IsBoxedStruct(ancestor.Closing) && operands.Any(ReadsPatternMembers) ? new BindingCopies(nested) : null)
        {
            EmitList.Separated(operands, " and ", rest, operand =>
                EmitPattern(operand, ConjunctionPrecedence, nested, rest, diagnostics));
        }

        writer.Append($"{{ }} {held}");
        hoisted!.Add(new HoistedTest($"({Ancestral(ancestor.Held, ancestor.Closing, held)} is {rest})"));
        hoisted.AddRange(nested);
        return true;
    }

    private static bool Unchecked(Pattern pattern, AncestorTest ancestor)
    {
        using var subject = Subject(ancestor.Closing);
        return pattern.Binding is null && ancestor.Test.Binding is null && pattern is not PropertyPattern { Subpatterns.Count: > 0 }
            && TypeNameEmitter.Emit(ancestor.Test.NarrowedType) == TypeNameEmitter.Emit(ancestor.Closing) && !Compared(ancestor.Test.NarrowedType);
    }

    private static string Ancestral(IMistType held, IMistType closing, string value)
    {
        if(EnteringBase(held, closing) is var (opening, ending))
        {
            return $"{opening}{value}{ending}";
        }

        var target = SlotBases.Answered(closing) is { } based ? SlotBases.Spelled(based) : TypeNameEmitter.EmitUnannotated(closing);
        return $"(({target}){value})";
    }
}