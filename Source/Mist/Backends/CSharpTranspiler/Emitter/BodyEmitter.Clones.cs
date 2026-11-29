using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitClone(CloneExpression clone, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        switch(clone)
        {
            case { } pending when LocalOwnership.IsElided(pending):
                EmitExpression(pending.Source, writer, diagnostics);
                break;

            case { CopiesOwnedFields: true } copy:
                StructCopyEmitter.EmitExpression(copy, writer, diagnostics);
                break;

            case { IsLifted: true } lifted:
                writer.Append(LiftedCloneEmitter.Render(lifted, diagnostics));
                break;

            case { } itself when IntrinsicCalls.ClonesAsItself(itself.Source.Type):
                EmitExpression(itself.Source, writer, diagnostics);
                break;

            case { Source.Type: TypeParameter parameter } bounded when CloneDerivation.ClonableBound(parameter) is null && OwnedTypes.ClassBound(parameter) is not null:
                writer.Append($"(({TypeNameEmitter.Emit(parameter)})");
                EmitSubExpression(bounded.Source, PrefixPrecedence, writer, diagnostics);
                writer.Append(".Clone())");
                break;

            default:
                EmitSubExpression(clone.Source, PrefixPrecedence, writer, diagnostics);
                writer.Append(".Clone()");
                break;
        }
    }
}