using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitRetyped(MemberAccessExpression access, string element, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var place = $"{RenderAt(access.Receiver, PostfixPrecedence, diagnostics)}.{TupleMemberNames.For(access)}";
        var held = TypeNameEmitter.Emit(((FieldResult)access.Member!).Field.Type);
        var intrinsics = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        writer.Append(TuplePositionReads.IsPlace(access.Receiver)
            ? $"{intrinsics}.As<{held}, {element}>(ref {intrinsics}.AsRef(in {place}))"
            : $"(({element})(object){place})");
    }
}