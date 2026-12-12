using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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

    private static List<Expression> SlotBindings(InvocationExpression invocation)
    {
        return SlotBindings(invocation, out _);
    }

    private static List<Expression> SlotBindings(InvocationExpression invocation, out int last)
    {
        last = -1;
        var bindings = new List<Expression>();

        if(CallTypeArguments(invocation) is not var (typeArguments, parameters, method))
        {
            return bindings;
        }

        var carriers = new List<Expression>();

        if(invocation.Receiver is MemberAccessExpression { Receiver: var dispatched and not TypeReferenceExpression } && AbstractDispatch.ReadsReceiver(method, dispatched))
        {
            carriers.Add(dispatched);
        }

        foreach(var (slot, argument) in RoutedCallSlots(typeArguments, parameters))
        {
            if(Carrier(invocation, slot, argument) is { } carrier && !carriers.Contains(carrier))
            {
                carriers.Add(carrier);
            }
        }

        foreach(var captured in WitnessedCallSlots(typeArguments, parameters).SelectMany(witnessed => WitnessCaptures(witnessed.Argument)))
        {
            if(!invocation.Captures.Contains(captured.Capture) && CarryingArgument(invocation, captured)?.Argument is { } carrier && !carriers.Contains(carrier))
            {
                carriers.Add(carrier);
            }
        }

        if(carriers.Count == 0)
        {
            return bindings;
        }

        var held = method.Modifiers.IsStatic ? null : (invocation.Receiver as MemberAccessExpression)?.Receiver;

        if(held is not (null or TypeReferenceExpression))
        {
            if(carriers.Contains(held) && RunsInPlace(held) && !IsBoundCallOperand(held))
            {
                bindings.Add(held);
            }
            else
            {
                bindings.AddRange(BoundAhead(held, Held(held)));
            }
        }

        last = invocation.Arguments.ToList().FindLastIndex(carriers.Contains);

        for(var i = 0; i <= last; i++)
        {
            var parameter = invocation.Parameters is { } declared && i < declared.Count ? declared[i] : null;
            var reading = parameter is not null && ArgumentKeywords.For(parameter).Length > 0 ? Reading.Reference : Reading.Value;
            bindings.AddRange(BoundAhead(invocation.Arguments[i], reading).Where(part => !bindings.Contains(part)).ToList());
        }

        foreach(var carrier in carriers)
        {
            if(!ReferenceEquals(carrier, held) && !IsPlainRead(carrier) && !bindings.Contains(carrier) && !IsBoundCallOperand(carrier))
            {
                bindings.Add(carrier);
            }
        }

        return bindings;
    }

    internal static bool IsBoundCallOperand(Expression operand)
    {
        return UnitHoisting.Substitution(operand) is not null || boundParts?.ContainsKey(operand) == true;
    }

    internal static SlotBindingKind StatementReceiverBinding(Expression receiver)
    {
        if(receiver is ThisExpression)
        {
            return SlotBindingKind.None;
        }

        var kind = StatementSlotBinding(receiver, Held(receiver) == Reading.Receiver, readOnly: false);
        return kind == SlotBindingKind.Location && ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is not null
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

    private static Expression? Carrier(InvocationExpression invocation, TypeParameter slot, IMistType? argument)
    {
        return argument switch
        {
            CapturedValue captured when invocation.Captures.Contains(captured.Capture) => (captured.Capture.Initializer as MemberAccessExpression)?.Receiver,
            CapturedValue captured => ReceiverRead(invocation, slot)?.Receiver ?? CarryingArgument(invocation, captured)?.Argument ?? Owning(invocation, captured.Capture),
            UnknownType or UnknownValueType => ReceiverRead(invocation, slot)?.Receiver,
            _ => null,
        };
    }

    private static Expression? Owning(InvocationExpression invocation, SlotCapture capture)
    {
        var parts = invocation.Receiver is MemberAccessExpression { Receiver: var receiver and not TypeReferenceExpression }
            ? invocation.Arguments.Prepend(receiver)
            : invocation.Arguments;

        return KeptLocal(capture) is null
            ? null
            : parts.FirstOrDefault(part => BodyWalker.DescendantsAndSelf(part).Any(node => SlotCapture.Of(node).Contains(capture)));
    }

    private static void EmitBoundCall(List<Expression> bindings, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var precedence = bindings.Count == 1 ? SwitchPrecedence + 1 : AssignmentPrecedence;
        var parts = bindings.Select(binding => (Rendered: RenderAt(binding, precedence, diagnostics), Name: TemporaryName())).ToList();
        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);

        try
        {
            for(var i = 0; i < bindings.Count; i++)
            {
                boundParts[bindings[i]] = parts[i].Name;
            }

            writer.Append(parts.Count == 1
                ? $"({parts[0].Rendered} switch {{ var {parts[0].Name} => "
                : $"(({string.Join(", ", parts.Select(part => part.Rendered))}) switch {{ ({string.Join(", ", parts.Select(part => "var " + part.Name))}) => ");
            emit();
            writer.Append(" })");
        }
        finally
        {
            boundParts = enclosing;
        }
    }
}