using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal enum SlotBindingKind
    {
        None,
        Value,
        Location,
        ReadonlyLocation,
    }

    // A receiver-only prefix ends at -1. C# needs statements when the switch arm would return void.
    internal static int? SlotBindingPrefix(InvocationExpression invocation)
    {
        return OptionalUnion.IsVoid(invocation.Method?.ReturnType ?? invocation.Type)
            && SlotBindings(invocation, out var last).Count > 0 ? last : null;
    }

    internal static bool IsBoundCallOperand(Expression operand)
    {
        return UnitHoisting.Substitution(operand) is not null || boundParts?.ContainsKey(operand) == true;
    }

    internal static SlotBindingKind StatementReceiverBinding(InvocationExpression call, Expression receiver)
    {
        var reading = CallReceiverReading(call, receiver);
        if(reading == Reading.Reference || (receiver is ThisExpression && !CopiesExtensionReceiver(call)))
        {
            return SlotBindingKind.None;
        }

        var kind = StatementSlotBinding(receiver, reading == Reading.Receiver, readOnly: false);
        return kind == SlotBindingKind.Location && ReadonlyStorage.Of(receiver, member: null, EmissionFlow.Graphs.Clones) is not null
            ? SlotBindingKind.ReadonlyLocation
            : kind;
    }

    internal static SlotBindingKind StatementSlotBinding(Expression operand, bool readsLocation, bool readOnly)
    {
        if(readsLocation && operand is ThisExpression or LocalReferenceExpression)
        {
            return SlotBindingKind.None;
        }

        if(readsLocation && IsDirectLocation(operand))
        {
            return readOnly ? SlotBindingKind.ReadonlyLocation : SlotBindingKind.Location;
        }

        return SlotBindingKind.Value;
    }

}