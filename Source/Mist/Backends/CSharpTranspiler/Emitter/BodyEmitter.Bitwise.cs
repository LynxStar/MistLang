using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static string RenderComplement(UnaryExpression unary, DiagnosticBag diagnostics)
    {
        var type = TypeNameEmitter.Emit(unary.Type);
        var value = Render(unary.Operand, diagnostics);
        if(EnumClosings.Declared(Unaliased(TypeNameEmitter.Closed(unary.Type))) is { Packing: not null, FlagWidth: var width } flags && width <= 64 && NativeEnum.Holds(flags))
        {
            return $"unchecked(({type})(~({value}) & ({type}){flags.OwnedFlags}UL))";
        }

        return $"unchecked(({type})(~({value})))";
    }

    private static string RenderBitwise(BinaryExpression binary, DiagnosticBag diagnostics)
    {
        var type = TypeNameEmitter.Emit(binary.Type);
        var left = Render(binary.Left, diagnostics);
        var right = Render(binary.Right, diagnostics);
        var countType = BitwiseOperators.IsShift(binary.OperatorKind) ? "int" : type;
        return $"unchecked(({type})((({type})({left})) {MapBinaryOperator(binary.OperatorKind)} (({countType})({right}))))";
    }
}