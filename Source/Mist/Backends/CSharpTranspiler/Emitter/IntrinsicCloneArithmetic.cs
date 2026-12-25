using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

// Cloning a fallible numeric contract maps its success through the wrapper without duplicating the checked operation.
internal static class IntrinsicCloneArithmetic
{
    public static bool Emit(Operator op, Operator source, ConcreteType clone, IReadOnlyList<string> operands,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ResultTypes.Of(op.ReturnType) is not { } target || ResultTypes.Of(source.ReturnType) is not { } original
            || operands.Count != 2
            || !ReferenceEquals(target.Success is ConstructedType closed ? closed.Definition : target.Success, clone))
        {
            return false;
        }

        var verb = op.Kind switch
        {
            OperatorKind.Plus => "AddChecked",
            OperatorKind.Minus => "SubtractChecked",
            OperatorKind.Star => "MultiplyChecked",
            OperatorKind.Slash => "DivideChecked",
            _ => "RemainderChecked",
        };
        var suffix = original.Success.Name == "Int32" ? "" : original.Success.Name;
        var result = TypeNameEmitter.Emit(target.Type);
        var name = OperatorMethods.Applies(op) ? OperatorMethods.Name(op) : $"operator {op.Symbol}";
        writer.WriteLine($"{MemberModifierEmitter.Emit(OperatorMethods.Modifiers(op), emitReadonly: false)}{result} {name}({ParameterEmitter.Emit(op.ParametersList, diagnostics)})");
        using(writer.Block())
        {
            writer.WriteLine($"var checkedResult = {TypeNames.Of("Standard.ResultArithmetic")}.{verb}{suffix}({string.Join(", ", operands)});");
            writer.WriteLine("if (!checkedResult.IsSuccess)");
            using(writer.Block())
            {
                writer.WriteLine($"return {result}.Failure({ResultPayloads.Read("checkedResult", original, ResultCase.Failure)});");
            }

            writer.WriteLine($"return {result}.Success(new {TypeNameEmitter.Emit(target.Success)}({ResultPayloads.Read("checkedResult", original, ResultCase.Success)}));");
        }

        return true;
    }
}