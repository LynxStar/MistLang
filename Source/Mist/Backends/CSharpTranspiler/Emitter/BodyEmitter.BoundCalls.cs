using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static List<Expression> SlotBindings(InvocationExpression invocation)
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

        var arguments = invocation.Arguments.ToList();
        var last = carriers.Max(carrier => arguments.FindIndex(argument => ReferenceEquals(argument, carrier)));

        if(held is not (null or TypeReferenceExpression))
        {
            var reading = Held(held);
            bindings.AddRange(carriers.Contains(held) && RunsInPlace(held)
                ? [held]
                : BoundAhead(held, reading, includeReads: last >= 0 && reading == Reading.Value));
        }

        for(var i = 0; i <= last; i++)
        {
            var byReference = invocation.Parameters is { } declared && i < declared.Count && ArgumentKeywords.For(declared[i]).Length > 0;

            bindings.AddRange(BoundAhead(invocation.Arguments[i], byReference ? Reading.Reference : Reading.Value, includeReads: true)
                .Where(part => !EvaluatesNothing(part) && !bindings.Contains(part)));
        }

        foreach(var carrier in carriers)
        {
            if(!ReferenceEquals(carrier, held) && !IsPlainRead(carrier) && !bindings.Contains(carrier) && boundParts?.ContainsKey(carrier) != true)
            {
                bindings.Add(carrier);
            }
        }

        return bindings.Any(part => !IsPlainRead(part)) ? bindings : [];
    }

    private static bool EvaluatesNothing(Expression part)
    {
        return part is LiteralExpression or VoidLiteralExpression or LambdaExpression or RegexLiteralExpression or TypeLiteralExpression
            || ConstantConversion.IntegerConstant(part) is not null;
    }

    private static string RenderBoundPart(Expression part, int precedence, DiagnosticBag diagnostics)
    {
        return part is FunctionReferenceExpression
            ? $"(({TypeNameEmitter.Emit(part.Type)})({Render(part, diagnostics)}))"
            : RenderAt(part, precedence, diagnostics);
    }

    private static BoundCallScope? BindAtStatement(Expression value, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is not InvocationExpression call || SlotBindings(call) is not { Count: > 0 } bindings)
        {
            return null;
        }

        var parts = PrepareBindings(bindings, AssignmentPrecedence, diagnostics);
        foreach(var part in parts)
        {
            writer.WriteLine($"var {part.Name} = {part.Rendered};");
        }

        return new BoundCallScope(parts);
    }

    private sealed class BoundCallScope : IDisposable
    {
        private readonly Dictionary<Expression, string>? enclosing;

        public BoundCallScope(List<(Expression Expression, string Rendered, string Name)> parts)
        {
            enclosing = boundParts;
            boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);
            foreach(var part in parts)
            {
                boundParts[part.Expression] = part.Name;
            }
        }

        public void Dispose()
        {
            boundParts = enclosing;
        }
    }

    private static void EmitBoundCall(List<Expression> bindings, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var precedence = bindings.Count == 1 ? SwitchPrecedence + 1 : AssignmentPrecedence;
        var parts = PrepareBindings(bindings, precedence, diagnostics);
        using var bound = new BoundCallScope(parts);
        writer.Append(parts.Count == 1
            ? $"({parts[0].Rendered} switch {{ var {parts[0].Name} => "
            : $"(({string.Join(", ", parts.Select(part => part.Rendered))}) switch {{ ({string.Join(", ", parts.Select(part => "var " + part.Name))}) => ");
        emit();
        writer.Append(" })");
    }

    private static List<(Expression Expression, string Rendered, string Name)> PrepareBindings(
        List<Expression> bindings, int precedence, DiagnosticBag diagnostics)
    {
        return [.. bindings.Select(part => (part, RenderBoundPart(part, precedence, diagnostics), TemporaryName()))];
    }
}