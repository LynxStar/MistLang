using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static InvocationExpression? ReturnedLoanCall(Expression expression)
    {
        return LocationOperand(expression) is InvocationExpression call
            && call.Receiver is not MemberAccessExpression { IsConditional: true }
            && GenericReadonlyLoan.ReturnsLoan(call.Method) && UnknownLocationRelays.Of(call) is null ? call : null;
    }

    private static void EmitReturnedLoan(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics, Expression? original = null)
    {
        var operand = original ?? call;
        var held = UnitHoisting.ReplacementOf(operand) ?? UnitHoisting.ReplacementOf(call);
        if(held is { IsLoan: true } loan)
        {
            writer.Append(loan.Text);
        }
        else if(held is not null || boundParts?.ContainsKey(operand) == true)
        {
            writer.Append($"new {GenericReadonlyLoan.Type(call.Type)}(in ");
            EmitLocation(operand, writer, diagnostics, readOnly: true);
            writer.Append(")");
        }
        else
        {
            EmitDirectCore(call, writer, diagnostics);
        }
    }

    private static string SpillReturnedLoan(InvocationExpression call, Expression operand, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = TemporaryName();
        writer.Write($"var {name} = ");
        EmitReturnedLoan(call, writer, diagnostics, operand);
        writer.Append(";");
        writer.AppendLine();
        return name;
    }

    private static void EmitDiscardedExpression(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ReturnedLoanCall(expression) is { } call)
        {
            EmitDirectCore(call, writer, diagnostics);
        }
        else if(expression is LambdaExpression { UnionCarrierDelegateType: null })
        {
            writer.Append($"({TypeNameEmitter.Emit(expression.Type)})(");
            EmitExpression(expression, writer, diagnostics);
            writer.Append(")");
        }
        else
        {
            var enclosing = discardedChange;
            discardedChange = expression;
            try
            {
                EmitExpression(expression, writer, diagnostics);
            }
            finally
            {
                discardedChange = enclosing;
            }
        }
    }

    private static void EmitLoanAlias(LocalVariable local, InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var hoisted = EmitHoisted(call, writer, diagnostics);
        var name = LocalNames.Identifier(local);
        var concrete = BorrowedCarrier.Supports(local.Type);
        writer.Write($"var {name} = ");
        if(concrete)
        {
            writer.Append($"{BorrowedCarrier.Type(local.Type, readOnly: true)}.FromGenericLoan(");
        }

        EmitReturnedLoan(call, writer, diagnostics);
        writer.Append(concrete ? ");" : ";");
        writer.AppendLine();
        borrowerAliases![local] = name;
    }
}