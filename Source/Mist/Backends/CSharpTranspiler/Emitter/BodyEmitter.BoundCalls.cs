using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private readonly record struct CallBinding(Expression Part, ByRefDirection Direction, bool IsArgumentValue)
    {
        public bool ByLocation => Direction != ByRefDirection.None;

        public bool ReadOnly => Direction == ByRefDirection.In;

        // The call still applies its parameter conversion, so the temporary has the operand's bound type.
        public string LocalType => Part switch
        {
            FunctionReferenceExpression => TypeNameEmitter.Emit(Part.Type),
            _ when IsArgumentValue => TypeNameEmitter.EmitInferable(Part.Type),
            _ => "var",
        };
    }

    internal static bool BindsCallOperands(InvocationExpression call)
    {
        return SlotBindings(call).Count > 0;
    }

    internal static bool ReadsSlotsFromOperands(InvocationExpression call)
    {
        return SlotCarriers(call).Count > 0;
    }

    private static List<Expression> SlotCarriers(InvocationExpression invocation)
    {
        var carriers = new List<Expression>();
        if(CallTypeArguments(invocation) is not var (typeArguments, parameters, method))
        {
            return carriers;
        }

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

        return carriers;
    }

    private static List<CallBinding> SlotBindings(InvocationExpression invocation)
    {
        var bindings = new List<CallBinding>();
        var carriers = SlotCarriers(invocation);
        if(carriers.Count == 0)
        {
            return bindings;
        }

        var held = invocation.Method is { Modifiers.IsStatic: false } ? (invocation.Receiver as MemberAccessExpression)?.Receiver : null;

        var arguments = invocation.Arguments.ToList();
        var last = carriers.Max(carrier => arguments.FindIndex(argument => ReferenceEquals(argument, carrier)));

        if(held is not (null or TypeReferenceExpression))
        {
            var reading = Held(held);
            var ahead = carriers.Contains(held) && RunsInPlace(held)
                ? [held]
                : BoundAhead(held, reading, includeReads: last >= 0 && reading == Reading.Value);
            foreach(var part in ahead)
            {
                add(part);
            }
        }

        for(var i = 0; i <= last; i++)
        {
            var current = arguments[i];
            var parameter = invocation.Parameters is { } declared && i < declared.Count ? declared[i] : null;
            var byReference = parameter is not null && ArgumentKeywords.For(parameter).Length > 0;

            if(byReference && current is not LocalReferenceExpression && IsDirectLocation(current))
            {
                var direction = parameter!.Modifier.Direction == ByRefDirection.In ? ByRefDirection.In : ByRefDirection.Ref;
                add(current, direction);
                continue;
            }

            var ahead = BoundAhead(current, byReference ? Reading.Reference : Reading.Value, includeReads: true);
            foreach(var part in ahead.SelectMany(BindableArgumentParts))
            {
                add(part, isArgumentValue: !byReference);
            }
        }

        foreach(var carrier in carriers)
        {
            if(!ReferenceEquals(carrier, held) && !IsPlainRead(carrier)
                && (carrier is not TupleLiteralExpression || !arguments.Contains(carrier)))
            {
                add(carrier);
            }
        }

        return bindings.Exists(binding => binding.ByLocation || !IsPlainRead(binding.Part)) ? bindings : [];

        void add(Expression part, ByRefDirection direction = ByRefDirection.None, bool isArgumentValue = false)
        {
            if(!bindings.Exists(binding => ReferenceEquals(binding.Part, part))
                && UnitHoisting.Substitution(part) is null && boundParts?.ContainsKey(part) != true)
            {
                bindings.Add(new CallBinding(part, direction, isArgumentValue));
            }
        }
    }

    private static IEnumerable<Expression> BindableArgumentParts(Expression part)
    {
        // Keep tuple construction at the call so its elements can receive the parameter's target types.
        if(part is TupleLiteralExpression tuple)
        {
            return tuple.Elements.SelectMany(BindableArgumentParts);
        }

        return EvaluatesNothing(part) ? [] : [part];
    }

    private static bool EvaluatesNothing(Expression part)
    {
        return part is LiteralExpression or VoidLiteralExpression or LambdaExpression or RegexLiteralExpression or TypeLiteralExpression
            || ConstantConversion.IntegerConstant(part) is not null;
    }

    private static string RenderBoundOperand(CallBinding binding, DiagnosticBag diagnostics)
    {
        var localType = binding.LocalType;
        return localType == "var"
            ? RenderAt(binding.Part, SwitchPrecedence + 1, diagnostics)
            : $"(({localType})({Render(binding.Part, diagnostics)}))";
    }

    private static BoundCallScope? BindAtStatement(Expression value, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is not InvocationExpression call || SlotBindings(call) is not { Count: > 0 } bindings)
        {
            return null;
        }

        var parts = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        foreach(var binding in bindings)
        {
            var localType = binding.LocalType;
            var rendered = binding.ByLocation ? RenderBoundLocation(binding, diagnostics)
                : RenderAt(binding.Part, AssignmentPrecedence, diagnostics);
            var name = TemporaryName();
            parts.Add(binding.Part, name);
            var modifier = RefKeywords.For(binding.ByLocation, binding.ReadOnly);
            var initializer = binding.ByLocation ? $"ref {rendered}" : rendered;
            writer.WriteLine($"{modifier}{localType} {name} = {initializer};");
        }

        return new BoundCallScope(parts);
    }

    private sealed class BoundCallScope : IDisposable
    {
        private readonly Dictionary<Expression, string>? enclosing;

        public BoundCallScope(Dictionary<Expression, string> parts)
        {
            enclosing = boundParts;
            boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);
            foreach(var (part, replacement) in parts)
            {
                boundParts[part] = replacement;
            }
        }

        public void Dispose()
        {
            boundParts = enclosing;
        }
    }

    private static void EmitBoundCall(
        InvocationExpression call, List<CallBinding> bindings, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // A tuple cannot hold ref-like operands or location carriers.
        var replacements = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        // An irrefutable pattern can bind each operand in a conditional ref expression.
        var returnsLocation = call.Signature?.Modifiers.IsRef == true;
        if(returnsLocation)
        {
            writer.Append("(");
        }

        foreach(var binding in bindings)
        {
            if(returnsLocation && replacements.Count > 0)
            {
                writer.Append(" && ");
            }

            var part = binding.Part;
            var rendered = binding.ByLocation ? RenderBoundLocation(binding, diagnostics)
                : RenderBoundOperand(binding, diagnostics);
            var name = TemporaryName();
            if(binding.ByLocation)
            {
                var reference = binding.ReadOnly ? $"System.Runtime.CompilerServices.Unsafe.AsRef(in {rendered})" : rendered;
                var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(part.Type));
                rendered = $"new {carrier}(ref {reference})";
                replacements.Add(part, $"{carrier}.Reference({name})");
            }
            else
            {
                replacements.Add(part, name);
            }

            writer.Append(returnsLocation ? $"{rendered} is var {name}" : $"({rendered} switch {{ var {name} => ");
        }

        using var bound = new BoundCallScope(replacements);
        if(returnsLocation)
        {
            writer.Append(" ? ref ");
        }

        emit();
        if(returnsLocation)
        {
            LifetimeLowering.RequireRuntime();
            writer.Append($" : ref MistOwnership.NoMatchingLocation<{TypeNameEmitter.EmitInferable(call.Type)}>())");
        }
        else
        {
            writer.Append(string.Concat(Enumerable.Repeat(" })", bindings.Count)));
        }
    }

    private static string RenderBoundLocation(CallBinding binding, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitLocation(binding.Part, writer, diagnostics, binding.ReadOnly);
        return writer.ToString();
    }
}