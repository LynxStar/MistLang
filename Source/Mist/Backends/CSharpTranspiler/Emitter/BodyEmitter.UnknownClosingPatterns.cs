using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitUnknownClosingTest(
        TypeTestPattern typeTest, PropertyPattern? property, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest is not { Refinement: null, TestsAbsence: false } || UnknownClosings.Of(typeTest.NarrowedType) is not { } closing)
        {
            return false;
        }

        ReportUnstatedElements(typeTest.NarrowedType, typeTest.Node, diagnostics);
        writer.Append(TypeNameEmitter.EmitAsPatternType(closing));
        var compared = Compared(typeTest.NarrowedType);
        var bindings = new[] { typeTest.Binding, property?.Binding }.OfType<LocalVariable>().ToList();
        var subpatterns = property?.Subpatterns ?? [];

        if(!compared && bindings.Count == 0 && subpatterns.Count == 0)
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

        hoisted.AddRange(bindings.Select(binding => new HoistedTest($"({TypeNameEmitter.Dynamic}){held} is var {LocalNames.Designation(binding)}")));
        AddDynamicMemberTests(subpatterns, held, hoisted, diagnostics);
        return true;
    }

    private static void AddDynamicMemberTests(
        IEnumerable<PropertySubpattern> subpatterns, string bound, List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        foreach(var subpattern in subpatterns)
        {
            var (text, nested) = RenderPattern(subpattern.Pattern, diagnostics);
            hoisted.Add(new HoistedTest($"(({TypeNameEmitter.Dynamic}){bound}).{IdentifierSpelling.Of(subpattern.MemberName)} is {text}"));
            hoisted.AddRange(nested);
        }
    }
}