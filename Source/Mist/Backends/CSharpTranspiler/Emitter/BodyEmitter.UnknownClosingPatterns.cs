using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitUnknownClosingTest(
        TypeTestPattern typeTest, PropertyPattern? property, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest.TestsAbsence || UnknownClosings.Of(typeTest.NarrowedType) is not { } closing)
        {
            return false;
        }

        ReportUnstatedElements(typeTest.NarrowedType, typeTest.Node, diagnostics);
        writer.Append(TypeNameEmitter.EmitAsPatternType(closing));
        var compared = Compared(typeTest.NarrowedType);
        var bindings = new[] { typeTest.Binding, property?.Binding }.OfType<LocalVariable>().ToList();

        if(!compared && typeTest.Refinement is null && bindings.Count == 0 && property is not { Subpatterns.Count: > 0 })
        {
            return true;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "unknown closing test", TypeDisplay.Mist(closing), typeTest.Node);
            return true;
        }

        var held = TemporaryName();
        writer.Append($" {held}");

        if(compared)
        {
            hoisted.AddRange(RuntimeComparisons(typeTest.NarrowedType, held, diagnostics).Select(test => new HoistedTest(test)));
        }

        if(typeTest.Refinement is { } refinement)
        {
            using var subject = Subject(closing);
            AddDynamicTest(refinement, closing, held, hoisted, diagnostics);
        }

        var bound = CopiedView(closing, held);
        hoisted.AddRange(bindings.Select(binding => new HoistedTest($"{bound} is var {LocalNames.Designation(binding)}", Binds: true)));
        if(property is not null)
        {
            AddDynamicMemberTests(property, held, hoisted, diagnostics);
        }

        return true;
    }

    private static void AddDynamicMemberTests(
        PropertyPattern property, string bound, List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        foreach(var subpattern in property.Subpatterns)
        {
            using var subject = Subject(subpattern.MemberType);
            var (text, nested) = RenderPattern(subpattern.Pattern, diagnostics);
            var member = InstanceSlotReads.Through(property, subpattern) is { Slot: var slot } && SlotRoutes.IsValueRouted(slot)
                ? SlotRoutes.Hidden(slot) : IdentifierSpelling.Of(subpattern.MemberName);
            var read = $"(({TypeNameEmitter.Dynamic}){bound}).{member}";
            var type = TypeParameterOccurrences.BearsUnknown(subpattern.MemberType) ? TypeNameEmitter.Dynamic : TypeNameEmitter.EmitUnannotated(subpattern.MemberType);
            hoisted.Add(new HoistedTest(type == TypeNameEmitter.Dynamic ? $"{OpenedRead(read, subpattern.MemberType, subpattern.Pattern)} is {text}" : $"({type}){read} is {text}"));
            hoisted.AddRange(nested);
        }
    }

    private static bool EmitUnknownClosingConjunction(ConjunctionPattern conjunction, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var operands = Conjuncts(conjunction).ToList();
        var at = hoisted is null ? -1 : operands.FindIndex(operand => UnknownClosings.Of(PatternTypeTest(operand)?.NarrowedType) is not null);

        if(at < 0 || at == operands.Count - 1)
        {
            return false;
        }

        EmitList.Separated(operands.Take(at + 1).ToList(), " and ", writer, operand =>
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics));
        var held = TemporaryName();
        writer.Append($" and var {held}");

        var tested = PatternTypeTest(operands[at])!.NarrowedType;
        using var subject = Subject(tested);

        foreach(var operand in operands.Skip(at + 1))
        {
            AddDynamicTest(operand, tested, held, hoisted!, diagnostics);
        }

        return true;
    }

    private static void AddDynamicTest(Pattern pattern, IMistType tested, string held, List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        var (text, nested) = RenderPattern(pattern, diagnostics);
        var read = WholeBindings(pattern).Any() ? CopiedView(UnknownClosings.Of(tested)!, held) : $"({TypeNameEmitter.Dynamic}){held}";
        hoisted.Add(new HoistedTest($"{read} is {text}"));
        hoisted.AddRange(nested);
    }

    private static string CopiedView(ConstructedType closing, string held)
    {
        return TypeNameEmitter.HasView(closing) ? Reencoding($"(({TypeNameEmitter.Dynamic}){held})", closing)
            : ViewedStructs.Is(closing) ? ViewedStructs.Copy(held) : $"({TypeNameEmitter.Dynamic}){held}";
    }
}