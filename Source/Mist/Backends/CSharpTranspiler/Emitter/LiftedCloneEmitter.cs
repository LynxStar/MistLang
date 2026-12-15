using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class LiftedCloneEmitter
{
    public static string Render(CloneExpression clone, DiagnosticBag diagnostics)
    {
        if(TypeNameEmitter.IsReferenceKind(OptionalUnion.InnerType(clone.Source.Type)!))
        {
            return $"{BodyEmitter.RenderAt(clone.Source, BodyEmitter.PostfixPrecedence, diagnostics)}?.Clone()";
        }

        var present = BodyEmitter.TemporaryName();
        var spelled = TypeNameEmitter.Emit(clone.Type);

        return $"({BodyEmitter.RenderAt(clone.Source, BodyEmitter.RelationalPrecedence, diagnostics)} is {{ }} {present} ? ({spelled})({present}.Clone()) : default({spelled}))";
    }
}