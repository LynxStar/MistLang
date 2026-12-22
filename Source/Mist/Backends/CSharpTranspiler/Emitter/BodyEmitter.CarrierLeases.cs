using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitLocatedLease(LocalVariable local, Expression source, bool awaitFollows, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = Requirement.Unrefined(TypeNameEmitter.Closed(local.Type));
        var replay = awaitFollows || LocalNames.ReplaysLoan(local);
        var operand = AsyncLoanOperand(source);
        if(!MaySelectLender(operand))
        {
            return false;
        }

        using var patterns = LocalNames.EnterPatterns();
        if(replay && EmitResumableLease(local, source, target, writer, diagnostics))
        {
            return true;
        }

        if(target is not UnionType union || !BorrowedCarrier.Supports(union))
        {
            return false;
        }

        var adapted = HasLenderSelection(operand) || !SameLocationType(operand.Type, target)
            || (operand is LocalReferenceExpression reference && AsyncOptionalLoanName(reference.Local) is not null);
        if(!adapted && !replay)
        {
            return false;
        }

        if(awaitFollows && HasLenderSelection(operand))
        {
            LocalNames.RefusedAlias(local);
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, local.DeclarationNode ?? source.Node, null,
                new NameValue(local.Name),
                new EnumValue("the selected lender cannot be reacquired after suspension. Keep the lease and its uses on the same side of the await"));
            return true;
        }

        if(awaitFollows || ContainsAwait(source) || PlanLender(source, stack: true) is not { } stack)
        {
            return false;
        }

        var name = LocalNames.Identifier(local);
        var payload = OptionalUnion.InnerType(union);
        var value = new CSharpWriter();
        if(payload is not null && AcceptsOptionalLender(stack, payload))
        {
            EmitStackOptionalPayload(stack, payload, readOnly: false, value, diagnostics);
        }
        else if(payload is null && AcceptsStackUnionLoan(stack, union))
        {
            new UnionBorrow(union, readOnly: false, deferred: false, value, diagnostics).Emit(stack);
        }
        else
        {
            return false;
        }

        writer.WriteLine($"var {name} = {value};");
        borrowerAliases![local] = name;
        return true;
    }

    private static bool EmitResumableLease(LocalVariable local, Expression source, IMistType target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = LocalNames.Identifier(local);
        var value = new CSharpWriter();
        var optional = OptionalUnion.InnerType(target);
        if(target is UnionType union && optional is null)
        {
            if(!BorrowedCarrier.Supports(union) || StoredLocations.StoresInline(union)
                || PlanLender(source, resumable: true) is not { } plan || !AcceptsUnionLoan(plan, union))
            {
                return false;
            }

            var type = TypeNameEmitter.EmitInferable(union);
            EmitUnionLoanValue(plan, union, type, value, diagnostics, resumable: true);
            writer.WriteLine($"var {name} = new {AsyncLentLocations.CellType(type)}({value});");
        }
        else if(PlanResumablePayload(source, optional ?? target) is { } lender)
        {
            if(optional is not null)
            {
                EmitOptionalLocation(lender, optional, value, diagnostics, resumable: true);
                writer.WriteLine($"var {name} = {value};");
                asyncOptionalAliases![local] = name;
                return true;
            }

            EmitPlainAsyncLocation(lender, new AsyncLoanProjection(target, IsOptional: false), value, diagnostics, resumable: true);
            writer.WriteLine($"var {name} = {value};");
        }
        else
        {
            return false;
        }

        LocalNames.BindReplayedLocation(local, $"{name}.Value");
        return true;
    }
}