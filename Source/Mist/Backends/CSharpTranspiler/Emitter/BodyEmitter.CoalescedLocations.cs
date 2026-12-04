using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static string EmitPresentLocation(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        var left = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Left.Type));
        var result = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Type));
        var unwrap = !OptionalUnion.IsOptional(result)
            && OptionalUnion.InnerType(left) is { } inner && TypeNameEmitter.IsValueKind(inner);
        var present = TemporaryName();
        LifetimeLowering.RequireRuntime();
        var helper = (unwrap, readOnly) switch
        {
            (true, true) => "PresentReadonlyPayload(in ",
            (true, false) => "PresentPayload(ref ",
            (false, true) => "PresentReadonlyLocation(in ",
            (false, false) => "PresentLocation(ref ",
        };
        writer.Append($"MistOwnership.{helper}");
        EmitLocation(coalesce.Left, writer, diagnostics, readOnly);
        writer.Append($") is {{ IsEmpty: false }} {present}");
        return $"{present}[0]";
    }

    private static void EmitCoalescedLocation(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        writer.Append("(");
        var present = EmitPresentLocation(coalesce, writer, diagnostics, readOnly);
        writer.Append($" ? ref {present} : ref ");
        EmitLocation(coalesce.Right, writer, diagnostics, readOnly);
        writer.Append(")");
    }
}