using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool inInterpolation;

    private static string RenderHole(Expression hole, DiagnosticBag diagnostics)
    {
        var enclosing = inInterpolation;
        inInterpolation = true;
        try
        {
            var rendered = Render(hole, diagnostics);
            return hole is LocalReferenceExpression local && TaggedOptional.Narrows(local) ? $"{rendered}.Payload" : rendered;
        }
        finally
        {
            inInterpolation = enclosing;
        }
    }

    private static void EmitAwait(CSharpWriter writer, Action<CSharpWriter> emitOperand)
    {
        if(!inInterpolation)
        {
            writer.Append("await ");
            emitOperand(writer);
            return;
        }

        var operand = new CSharpWriter();
        emitOperand(operand);
        var value = operand.ToString();
        if(value.StartsWith('('))
        {
            // Inside an interpolation C# can parse await followed by '(' as an invocation of the identifier.
            var task = TemporaryName();
            writer.Append($"({value} switch {{ var {task} => await {task} }})");
            return;
        }

        writer.Append(value.StartsWith("global::", StringComparison.Ordinal) ? $"(await {value})" : $"await {value}");
    }
}