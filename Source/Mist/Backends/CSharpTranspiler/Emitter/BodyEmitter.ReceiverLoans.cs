using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool SuppliesStorageForm(InvocationExpression call)
    {
        var callee = QualifiedCall.Callee(call);
        if(call.Receiver is MemberAccessExpression { IsConditional: true } || !AsyncStructReceiver.HasStorageForm(callee))
        {
            return false;
        }

        var member = AsyncPromotion.Declaration(callee!);
        return Operands.ReceiverOf(call) is { } receiver
            ? SuppliesAsyncReceiver(receiver, receiver is ThisExpression && StoredDefaults.Of(member) is not null ? ReceiverSpelling.CellOwner ?? receiver.Type : receiver.Type, member) || (StoredDefaults.Synchronous(callee) is not null && IsUnsharedValue(receiver))
            : ReceiverSpelling.HasCell && LendsOwnReceiver(member);
    }

    private static bool IsUnsharedValue(Expression receiver)
    {
        return receiver is not ThisExpression && AsyncReceiverStorage.Location(receiver) is null && AsyncReceiverStorage.CopyRefusal(receiver) is null
            && !IsSuspendingPlainSelection(receiver);
    }

    internal static bool SuppliesAsyncReceiver(Expression receiver, IMistType type, object member)
    {
        if(receiver is ThisExpression)
        {
            return ReceiverSpelling.CellOwner is { } self && SameLocationType(self, type) && LendsOwnReceiver(member);
        }

        return AsyncReceiverStorage.Location(receiver) is { } location
            && (AsyncLentLocations.EmitCell(location, type, new CSharpWriter()) is null || PlanReceiverLoan(location, type, member) is not null);
    }

    internal static string AsReceiverLoan(string cell, IMistType type, object member)
    {
        return AsyncReceiverSignatures.TakesLoan(member) ? $"({AsyncLoanRuntime.PlainType(TypeNameEmitter.EmitInferable(type))}){cell}" : cell;
    }

    private static bool LendsOwnReceiver(object member)
    {
        return !ReceiverSpelling.IsLent || AsyncReceiverSignatures.TakesLoan(member);
    }

    private static bool EmitAsyncReceiverLoan(Expression location, IMistType type, object member, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(PlanReceiverLoan(location, type, member) is not { } plan)
        {
            return false;
        }

        EmitReceiverLoan(plan, type, writer, diagnostics);
        return true;
    }

    private static void EmitReceiverLoan(LenderPlan.Leaf plan, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"new {AsyncLoanRuntime.PlainType(TypeNameEmitter.EmitInferable(type))}(");
        if(plan.Storage!.Element is null && ResumableLocationRoot(plan.Operand) is null && ReferenceEquals(plan.Storage.Place.Root, BodyView.ThisRoot))
        {
            writer.Append($"() => ref {Render(plan.Operand, diagnostics)}");
        }
        else
        {
            EmitPlannedAsyncLocation(plan, writer, diagnostics, resumable: true);
        }

        writer.Append(")");
    }

    private static LenderPlan.Leaf? PlanReceiverLoan(Expression location, IMistType type, object member)
    {
        return AsyncReceiverSignatures.TakesLoan(member) ? PlanReceiverLoan(location, type) : null;
    }

    private static bool LosesHeldStorage(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression { IsConditional: false, Receiver: var receiver } && QualifiedCall.Callee(call) is { } callee
            && AsyncStructReceiver.HasStorageForm(callee) && StoredDefaults.Of(AsyncPromotion.Declaration(callee)) is { Member: var member }
            && AsyncReceiverSignatures.RefusesLoan(member) && !SuppliesStorageForm(call)
            && AsyncReceiverStorage.Location(receiver) is { } location && PlanReceiverLoan(location, receiver.Type) is not null;
    }

    private static LenderPlan.Leaf? PlanReceiverLoan(Expression location, IMistType type)
    {
        var operand = Operands.Unwrapped(location);
        if(!SameLocationType(operand.Type, type) || NeedsWritableTemporary(operand)
            || LenderStorage.Of(operand, static (field, _, _) => !field.Modifiers.IsReadonly && field.DeclaringType?.Modifiers.IsReadonly != true) is not { } storage
            || BodyWalker.DescendantsAndSelf(operand).OfType<Expression>().Any(IsAlreadyPlaced))
        {
            return null;
        }

        var isStable = storage.Element is not null || ResumableLocationRoot(operand) is not null || storage.Place.Root switch
        {
            LocalVariable local => LocalNames.HasCell(local),
            var root => ReferenceEquals(root, BodyView.ThisRoot)
                && (ReceiverSpelling.HasCell || (ImplicitReceiver is ClassType && !ReceiverSpelling.Carries)),
        };
        return isStable ? new LenderPlan.Leaf(operand, HasLender: true, PatternBinding: false, storage) : null;
    }

    private static bool IsAlreadyPlaced(Expression part)
    {
        return part is BackingFieldReferenceExpression || UnitHoisting.Substitution(part) is not null || boundParts?.ContainsKey(part) == true
            || LifetimeLowering.LentAt(part) is not null || LifetimeLowering.MarksAfter(part).Any();
    }

    internal static bool ReplaysLentReceiver(Expression expression)
    {
        return !blockingAwaits && ReceiverSpelling.IsLent && AsyncReceiverLoans.SettlesBeforeUse(expression);
    }
}