using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// An argument lent by location (<see cref="LendingConvention.ByLocation"/>) after the <c>ref</c> its parameter takes: a
    /// storage location as itself, and a fresh value through the temporary the statement holds it in, so the callee's changes
    /// reach the value the caller later releases. A fresh value no statement holds lives in an array of one, the only other
    /// storage C# lets a call make for itself.
    /// </summary>
    private static bool EmitLocated(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !LendingConvention.ByLocation(parameter))
        {
            return false;
        }

        if(!FreshLeaves.All(argument))
        {
            EmitExpression(argument, writer, diagnostics);
            return true;
        }

        if(LifetimeLowering.LentAt(argument) is var (temp, flag))
        {
            writer.Append($"MistOwnership.Lent(ref {temp}, ");
            EmitMarked(argument, writer, diagnostics);
            writer.Append($", ref {flag})");
            return true;
        }

        writer.Append(LifetimeLowering.LocatedAt(argument) is { } located
            ? $"MistOwnership.Lent(ref {located}, "
            : $"MistOwnership.Lent(ref (new {TypeNameEmitter.EmitInferable(argument.Type)}[1])[0], ");
        EmitMarked(argument, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitLentCopy(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !LendingConvention.LendsCopy(parameter, argument.Type) || FreshLeaves.All(argument))
        {
            return false;
        }

        writer.Append(LifetimeLowering.LendCopy());
        EmitExpression(argument, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static string LentOperand(CastOperator? conversion, Expression operand, DiagnosticBag diagnostics)
    {
        if(conversion is null || CloneDemand.Clones is not { } clones || !LendingConvention.ClonesOperand(conversion.SourceParameter, operand, clones))
        {
            return Render(operand, diagnostics);
        }

        var counter = 0;
        return StructCopyEmitter.Copy(RenderAt(operand, PostfixPrecedence, diagnostics), OwnedStructCopies.Of(operand.Type, clones), clones, ref counter);
    }

    private static string? LeaseLocation(LocalDeclarationStatement declaration)
    {
        return StructLeases.Of(declaration, LifetimeLowering.Active.Ownership ?? LocalOwnership.Empty) switch
        {
            StructLease.Location => "ref ",
            StructLease.ReadonlyLocation => "ref readonly ",
            _ => null,
        };
    }
}