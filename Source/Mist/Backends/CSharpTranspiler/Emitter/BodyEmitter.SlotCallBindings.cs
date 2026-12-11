using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    // A C# switch expression cannot have a void arm.
    internal static bool NeedsSlotBindingStatement(InvocationExpression invocation)
    {
        return OptionalUnion.IsVoid(invocation.Method?.ReturnType ?? invocation.Type) && SlotBindings(invocation).Count > 0;
    }

    private static List<Expression> SlotBindings(InvocationExpression invocation, bool preserveReads = false)
    {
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
            bindings.AddRange(carriers.Contains(held) && RunsInPlace(held) && boundParts?.ContainsKey(held) != true
                ? [held] : BoundAhead(held, Held(held), preserveReads));
        }

        var last = carriers.Max(carrier => invocation.Arguments.ToList().FindIndex(argument => ReferenceEquals(argument, carrier)));

        for(var i = 0; i <= last; i++)
        {
            var byReference = invocation.Parameters is { } declared && i < declared.Count && ArgumentKeywords.For(declared[i]).Length > 0;

            bindings.AddRange(BoundAhead(invocation.Arguments[i], byReference ? Reading.Reference : Reading.Value, preserveReads)
                .Where(part => !bindings.Contains(part)));
        }

        foreach(var carrier in carriers)
        {
            if(!ReferenceEquals(carrier, held) && !IsPlainRead(carrier) && !bindings.Contains(carrier) && boundParts?.ContainsKey(carrier) != true)
            {
                bindings.Add(carrier);
            }
        }

        return bindings;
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
        var parts = bindings.Select(part => (Rendered: RenderAt(part, precedence, diagnostics), Name: TemporaryName())).ToList();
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

    private static void EmitHoistedCall(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is not InvocationExpression invocation || !NeedsSlotBindingStatement(invocation))
        {
            writer.WriteLine($"{Render(expression, diagnostics)};");
            return;
        }

        var bindings = SlotBindings(invocation, preserveReads: true);
        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);

        try
        {
            foreach(var part in bindings)
            {
                var name = TemporaryName();
                if(invocation.Receiver is MemberAccessExpression access && ReferenceEquals(part, access.Receiver) && RunsInPlace(part))
                {
                    writer.Write($"scoped ref {TypeNameEmitter.EmitInferable(part.Type)} {name} = ref ");
                    EmitLocation(part, writer, diagnostics);
                    writer.Append(";");
                    writer.AppendLine();
                }
                else
                {
                    writer.WriteLine($"{TypeNameEmitter.EmitInferable(part.Type)} {name} = {Render(part, diagnostics)};");
                }

                boundParts[part] = name;
            }

            writer.WriteLine($"{Render(expression, diagnostics)};");
        }
        finally
        {
            boundParts = enclosing;
        }
    }
}