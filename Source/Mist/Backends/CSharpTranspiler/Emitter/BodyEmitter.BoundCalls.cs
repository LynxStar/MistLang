using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private readonly record struct CallBinding(Expression Part, ByRefDirection Direction, bool IsArgumentValue, Expression? ResumableLocation)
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

    internal static bool HasDependentCallSlot(InvocationExpression call)
    {
        return (CallTypeArguments(call) is var (_, parameters, _) && parameters.Any(parameter => parameter.IsDependent))
            || ReadsSlotsFromOperands(call);
    }

    private static List<Expression> SlotCarriers(InvocationExpression invocation)
    {
        var carriers = new List<Expression>();
        if(CallTypeArguments(invocation) is not var (typeArguments, parameters, method))
        {
            return carriers;
        }

        if(invocation.Receiver is MemberAccessExpression { Receiver: var dispatched and not TypeReferenceExpression } && AbstractDispatch.ReadsReceiver(method, dispatched, invocation.DefaultClosing))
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

        foreach(var captured in FactoredCallCaptures(typeArguments, parameters))
        {
            if(!invocation.Captures.Contains(captured.Capture) && Owning(invocation, captured.Capture) is { } owner && !carriers.Contains(owner))
            {
                carriers.Add(owner);
            }
        }

        return carriers;
    }

    private static List<CallBinding> SlotBindings(InvocationExpression invocation)
    {
        return SlotBindings(invocation, out _);
    }

    private static List<CallBinding> SlotBindings(InvocationExpression invocation, out int last)
    {
        last = -1;
        var bindings = new List<CallBinding>();
        var carriers = SlotCarriers(invocation);
        if(carriers.Count == 0)
        {
            return bindings;
        }

        var held = invocation.Method is { Modifiers.IsStatic: false } ? (invocation.Receiver as MemberAccessExpression)?.Receiver : null;

        var arguments = invocation.Arguments.ToList();
        last = arguments.FindLastIndex(carriers.Contains);

        if(held is not (null or TypeReferenceExpression)
            && CallReceiverReading(invocation, held) is var reading && reading != Reading.Reference)
        {
            var carriesSlot = carriers.Contains(held);
            var location = RoutedReceiverLocation(invocation, held);
            if(location != ByRefDirection.None)
            {
                add(held, location, resumableLocation: ResumableCallLocation(held, arguments));
            }
            else
            {
                var ahead = carriesSlot && RunsInPlace(held)
                    ? [held]
                    : BoundAhead(held, reading, includeReads: last >= 0 && reading == Reading.Value);
                foreach(var part in ahead)
                {
                    add(part);
                }
            }
        }

        for(var i = 0; i <= last; i++)
        {
            var current = arguments[i];
            var parameter = invocation.Parameters is { } declared && i < declared.Count ? declared[i] : null;
            var byReference = parameter is not null && ArgumentKeywords.For(parameter).Length > 0;

            if(byReference && current is not LocalReferenceExpression && IsDirectLocation(current))
            {
                var following = arguments.Skip(i + 1);
                if(!ReplaysLocalCallLocation(current, following))
                {
                    var direction = parameter!.Modifier.Direction == ByRefDirection.In ? ByRefDirection.In : ByRefDirection.Ref;
                    add(current, direction, resumableLocation: ResumableCallLocation(current, following));
                }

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

        void add(Expression part, ByRefDirection direction = ByRefDirection.None, bool isArgumentValue = false, Expression? resumableLocation = null)
        {
            if(!bindings.Exists(binding => ReferenceEquals(binding.Part, part))
                && UnitHoisting.Substitution(part) is null && boundParts?.ContainsKey(part) != true)
            {
                bindings.Add(new CallBinding(part, direction, isArgumentValue, resumableLocation));
            }
        }
    }

    internal static ByRefDirection RoutedReceiverLocation(InvocationExpression call, Expression receiver)
    {
        if(receiver is TypeReferenceExpression || CallReceiverReading(call, receiver) != Reading.Receiver
            || HasStableReceiverLocation(receiver) || !IsDirectLocation(receiver))
        {
            return ByRefDirection.None;
        }

        return ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is not null
            || IsReadonlyReceiverElement(receiver)
                ? ByRefDirection.In
                : ByRefDirection.Ref;
    }

    internal static bool CopiesExtensionReceiver(InvocationExpression call)
    {
        return call.Method is { Modifiers.IsStatic: false } method && ExtensionCalls.Carrier(method) is not null && !StructReceivers.ByLocation(method);
    }

    private static Reading CallReceiverReading(InvocationExpression call, Expression receiver)
    {
        if(AsyncStructReceiver.NeedsCell(QualifiedCall.Callee(call)))
        {
            return AsyncReceiverStorage.Location(receiver) is null ? Reading.Value : Reading.Reference;
        }

        return CopiesExtensionReceiver(call) || TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(receiver.Type))
            ? Reading.Value
            : Held(receiver);
    }

    private static bool HasStableReceiverLocation(Expression receiver)
    {
        return receiver switch
        {
            LocalReferenceExpression { Local.IsRef: false } or ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                when Held(owner) == Reading.Receiver => HasStableReceiverLocation(owner),
            _ => false,
        };
    }

    private static bool IsReadonlyReceiverElement(Expression receiver)
    {
        return receiver switch
        {
            IndexExpression { Indexer: null } index => Requirement.Unrefined(TypeNameEmitter.Closed(index.Receiver.Type)) is ConstructedType holder
                && holder.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                when Held(owner) == Reading.Receiver => IsReadonlyReceiverElement(owner),
            _ => false,
        };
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
        var loans = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        foreach(var binding in bindings)
        {
            if(binding.ResumableLocation is { } root)
            {
                parts.Add(binding.Part, BindResumableLocation(binding.Part, root, binding.ReadOnly, writer, diagnostics));
                continue;
            }

            if(binding.ReadOnly && ReturnedLoanCall(binding.Part) is { } returned)
            {
                loans.Add(binding.Part, SpillReturnedLoan(returned, binding.Part, writer, diagnostics));
                continue;
            }

            var localType = binding.LocalType;
            var rendered = binding.ByLocation ? RenderBoundLocation(binding.Part, binding.ReadOnly, diagnostics)
                : RenderAt(binding.Part, AssignmentPrecedence, diagnostics);
            var name = TemporaryName();
            parts.Add(binding.Part, name);
            var modifier = RefKeywords.For(binding.ByLocation, binding.ReadOnly);
            var initializer = binding.ByLocation ? $"ref {rendered}" : rendered;
            writer.WriteLine($"{modifier}{localType} {name} = {initializer};");
        }

        return new BoundCallScope(parts, loans);
    }

    private sealed class BoundCallScope : IDisposable
    {
        private readonly Dictionary<Expression, string>? enclosing;

        private readonly UnitHoisting.Hoisting? loanScope;

        public BoundCallScope(Dictionary<Expression, string> parts, Dictionary<Expression, string>? loans = null)
        {
            if(loans is { Count: > 0 })
            {
                loanScope = new([], []);
                foreach(var (expression, name) in loans)
                {
                    loanScope.Bind(expression, name, isLoan: true);
                }
            }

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
            loanScope?.Dispose();
        }
    }

    private static void EmitCallWithBindings(InvocationExpression call, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(SlotBindings(call) is { Count: > 0 } bindings)
        {
            EmitBoundCall(call, bindings, () => EmitRestoringCall(call, emit, writer, diagnostics), writer, diagnostics);
            return;
        }

        EmitRestoringCall(call, emit, writer, diagnostics);
    }

    private static void EmitBoundCall(
        InvocationExpression call, List<CallBinding> bindings, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // A tuple cannot hold ref-like operands or location carriers.
        var replacements = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        var loans = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        // An irrefutable pattern can bind each operand in a conditional ref expression.
        var returnsLocation = call.Signature?.Modifiers.IsRef == true && !GenericReadonlyLoan.ReturnsLoan(call.Method);
        if(returnsLocation)
        {
            writer.Append("(");
        }

        foreach(var binding in bindings)
        {
            if(returnsLocation && (replacements.Count > 0 || loans.Count > 0))
            {
                writer.Append(" && ");
            }

            var part = binding.Part;
            if(binding.ResumableLocation is { } root)
            {
                var saved = CaptureLocationRoot(root, binding.ReadOnly, diagnostics);
                var storage = TemporaryName();
                replacements.Add(part, saved.Restore(part, storage, binding.ReadOnly, diagnostics));
                writeBinding(saved.Value, storage);
                continue;
            }

            if(binding.ReadOnly && ReturnedLoanCall(part) is { } returned)
            {
                var loan = new CSharpWriter();
                EmitReturnedLoan(returned, loan, diagnostics, part);
                var temporary = TemporaryName();
                loans.Add(part, temporary);
                writeBinding(loan.ToString(), temporary);
                continue;
            }

            var rendered = binding.ByLocation ? RenderBoundLocation(part, binding.ReadOnly, diagnostics)
                : RenderBoundOperand(binding, diagnostics);
            var name = TemporaryName();
            if(binding.ByLocation)
            {
                var reference = binding.ReadOnly ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {rendered})" : rendered;
                var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(part.Type));
                rendered = $"new {carrier}(ref {reference})";
                replacements.Add(part, $"{carrier}.{(binding.ReadOnly ? "ReadonlyReference" : "Reference")}({name})");
            }
            else
            {
                replacements.Add(part, name);
            }

            writeBinding(rendered, name);
        }

        using var bound = new BoundCallScope(replacements, loans);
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

        void writeBinding(string source, string local)
        {
            writer.Append(returnsLocation ? $"{source} is var {local}" : $"({source} switch {{ var {local} => ");
        }
    }

    private static string RenderBoundLocation(Expression part, bool readOnly, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitLocation(part, writer, diagnostics, readOnly);
        return writer.ToString();
    }
}