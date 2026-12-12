using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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

    private readonly record struct SlotBinding(Expression Operand, SlotBindingKind Kind = SlotBindingKind.Value);

    // A C# switch expression cannot have a void arm.
    internal static bool NeedsSlotBindingStatement(InvocationExpression invocation)
    {
        return OptionalUnion.IsVoid(invocation.Method?.ReturnType ?? invocation.Type) && SlotBindings(invocation).Count > 0;
    }

    private static List<SlotBinding> SlotBindings(InvocationExpression invocation, bool statement = false)
    {
        var bindings = new List<SlotBinding>();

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
            if(!statement && carriers.Contains(held) && RunsInPlace(held) && boundParts?.ContainsKey(held) != true)
            {
                bindings.Add(new SlotBinding(held));
            }
            else
            {
                AddSlotOperand(bindings, held, Held(held), statement);
            }
        }

        var last = carriers.Max(carrier => invocation.Arguments.ToList().FindIndex(argument => ReferenceEquals(argument, carrier)));

        for(var i = 0; i <= last; i++)
        {
            var parameter = invocation.Parameters is { } declared && i < declared.Count ? declared[i] : null;
            var reading = parameter is not null && ArgumentKeywords.For(parameter).Length > 0 ? Reading.Reference : Reading.Value;
            AddSlotOperand(bindings, invocation.Arguments[i], reading, statement, parameter?.Modifier.Direction == ByRefDirection.In);
        }

        foreach(var carrier in carriers)
        {
            if(!ReferenceEquals(carrier, held) && !IsPlainRead(carrier) && !bindings.Exists(binding => ReferenceEquals(binding.Operand, carrier))
                && boundParts?.ContainsKey(carrier) != true)
            {
                bindings.Add(new SlotBinding(carrier));
            }
        }

        return bindings;
    }

    private static void AddSlotOperand(List<SlotBinding> bindings, Expression operand, Reading reading, bool statement, bool readOnly = false)
    {
        if(!statement)
        {
            bindings.AddRange(BoundAhead(operand, reading)
                .Where(part => !bindings.Exists(binding => ReferenceEquals(binding.Operand, part)))
                .Select(part => new SlotBinding(part)).ToList());
            return;
        }

        if(UnitHoisting.Substitution(operand) is not null || boundParts?.ContainsKey(operand) == true
            || bindings.Exists(binding => ReferenceEquals(binding.Operand, operand)))
        {
            return;
        }

        var kind = StatementSlotBinding(operand, readsLocation: reading != Reading.Value, readOnly);
        if(kind == SlotBindingKind.Location && reading == Reading.Receiver
            && ReadonlyStorage.Of(operand, member: null, FlowGraphs.Shared.Clones) is not null)
        {
            kind = SlotBindingKind.ReadonlyLocation;
        }

        if(kind != SlotBindingKind.None)
        {
            bindings.Add(new SlotBinding(operand, kind));
        }
    }

    internal static SlotBindingKind StatementSlotBinding(Expression operand, bool readsLocation, bool readOnly)
    {
        if(operand is ThisExpression || (readsLocation && operand is LocalReferenceExpression))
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

    private static void EmitBoundCall(List<SlotBinding> bindings, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var precedence = bindings.Count == 1 ? SwitchPrecedence + 1 : AssignmentPrecedence;
        var parts = bindings.Select(binding => (Rendered: RenderAt(binding.Operand, precedence, diagnostics), Name: TemporaryName())).ToList();
        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);

        try
        {
            for(var i = 0; i < bindings.Count; i++)
            {
                boundParts[bindings[i].Operand] = parts[i].Name;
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

    private static void EmitHoistedCall(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is not InvocationExpression invocation || !NeedsSlotBindingStatement(invocation))
        {
            writer.WriteLine($"{Render(expression, diagnostics)};");
            return;
        }

        var bindings = SlotBindings(invocation, statement: true);
        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);

        try
        {
            foreach(var (operand, kind) in bindings)
            {
                var name = TemporaryName();
                if(kind is SlotBindingKind.Location or SlotBindingKind.ReadonlyLocation)
                {
                    var readOnly = kind == SlotBindingKind.ReadonlyLocation;
                    writer.Write($"scoped {RefKeywords.For(true, readOnly)}var {name} = ref ");
                    EmitLocation(operand, writer, diagnostics, readOnly);
                    writer.Append(";");
                    writer.AppendLine();
                }
                else
                {
                    writer.WriteLine($"{TypeNameEmitter.EmitInferable(operand.Type)} {name} = {Render(operand, diagnostics)};");
                }

                boundParts[operand] = name;
            }

            writer.WriteLine($"{Render(expression, diagnostics)};");
        }
        finally
        {
            boundParts = enclosing;
        }
    }
}