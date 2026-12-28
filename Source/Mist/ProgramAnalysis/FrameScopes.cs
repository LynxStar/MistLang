using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// These scopes follow emitted C# ref-safety: ref-struct results inherit the narrowest lent
/// input, while a local keeps its declaration's scope across assignments. Null means no frame
/// tie; parameter values belong to their caller.
/// </summary>
internal static class FrameScopes
{
    public const string StackMemory = "stackalloc memory";

    public static string? Value(Expression expression, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return expression switch
        {
            StackallocExpression => StackMemory,
            LocalReferenceExpression { Local: var local } => locals.TryGetValue(local, out var frame) ? frame.Value : null,
            _ when SourcePlace.Of(expression).InstanceReceiver is { } instance
                => Held(instance, locals),
            ExtensionPropertyAccessExpression extension => Held(extension.Receiver, locals),
            InvocationExpression call when RefStructs.Is(call.Type)
                => Narrowest([LentReceiver(call, locals), HeldReceiver(call, locals), .. Lent(call.Arguments, call.Parameters, locals)]),
            NewExpression creation when RefStructs.Is(creation.Type)
                => Narrowest([.. Lent(creation.Arguments, creation.Constructor?.ParametersList, locals),
                    .. creation.Initializer.Select(entry => Held(entry.Value, locals))]),
            BinaryExpression or UnaryExpression when AppliedOperator.Of(expression) is { } applied && RefStructs.Is(applied.Site.Type)
                => Narrowest([.. Lent(applied.Operands, applied.Method.ParametersList, locals)]),
            IndexExpression index when RefStructs.Is(index.Type) => Narrowest([Held(index.Receiver, locals), Held(index.Index, locals)]),
            ImplicitConversionExpression conversion => Value(conversion.Operand, locals),
            CastExpression cast => Value(cast.Operand, locals),
            AsExpression converted => Value(converted.Operand, locals),
            SwitchExpression switched => Narrowest([.. switched.Arms.Select(arm => Value(arm.Result, locals))]),
            CoalesceExpression coalesce => Narrowest([Value(coalesce.Left, locals), Value(coalesce.Right, locals)]),
            AssignmentExpression { IsCoalescing: false } assignment => Value(assignment.Value, locals),
            ReplaceExpression replace => Value(replace.Slot, locals),
            _ => null,
        };
    }

    public static string? Referent(Expression expression, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return SourcePlace.Of(expression) switch
        {
            { Local: { Parameter: { } parameter } local } => parameter.Modifier.IsRef ? null : $"parameter '{local.Name}'",
            { Local: { IsRef: true } local } => locals.TryGetValue(local, out var frame) ? frame.Referent : null,
            { Local: { } local } => $"local '{local.Name}'",
            { Site: ThisExpression self } => OwnedTypes.IsValue(self.Type) ? Receiver(self.Type) : "'this'",
            { ImplicitValueOwner: { } owner } => Receiver(owner),
            { ValueHolder: { } held } => Referent(held, locals),
            { Index: { } index } when IsSpan(index.Receiver.Type) => Value(index.Receiver, locals),
            { Index: { } index, Indexer: { Modifiers.IsRef: true } indexer }
                => Narrowest([Held(index.Receiver, locals), .. Lent([index.Index], indexer.ParametersList, locals)]),
            { ReturnsRef: true, Call: { } call }
                => Narrowest([LentReceiver(call, locals), HeldReceiver(call, locals), .. Lent(call.Arguments, call.Parameters, locals)]),
            { Property.Modifiers.IsRef: true, Receiver: { } accessed } => Held(accessed, locals),
            { Site: ImplicitConversionExpression { Operator: null } conversion } => Referent(conversion.Operand, locals),
            _ => null,
        };
    }

    public static (string Where, string Why)? Destination(Expression target, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return SourcePlace.Of(target) switch
        {
            { Local: { Parameter: not null } local } => ($"parameter '{local.Name}'", "a parameter's value belongs to the caller"),
            { Local: { } local } when locals.TryGetValue(local, out var frame) && frame.Value is not null => null,
            { Local: { IsRef: true } local }
                => ($"the storage '{local.Name}' refers to", "that storage was not declared from a stack-bound value, so what it holds may leave the method"),
            { Local: { } local }
                => ($"local '{local.Name}'", $"'{local.Name}' was not declared from a stack-bound value, so what it holds may leave the method"),
            { Self: true } => ("'this'", "the receiver belongs to the caller"),
            { Field: { Modifiers.IsStatic: false } field, Receiver: null } => ($"field '{field.Name}' of 'this'", "the receiver belongs to the caller"),
            { Field: { Modifiers.IsStatic: false } field, Receiver: { } accessed }
                when RefStructs.Is(accessed.Type) && Destination(accessed, locals) is { } holder
                => ($"field '{field.Name}' of {holder.Where}", holder.Why),
            { Property: { Modifiers.IsStatic: false } property, Receiver: { } accessed }
                when RefStructs.Is(accessed.Type) && Destination(accessed, locals) is { } holder
                => ($"property '{property.Name}' of {holder.Where}", holder.Why),
            _ => null,
        };
    }

    private static string? Held(Expression? value, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return value is not null && RefStructs.Is(value.Type) ? Value(value, locals) : null;
    }

    private static string? LentReceiver(InvocationExpression call, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return call.Signature is { ClrReceiver: { IsRef: true, IsScoped: false } } && Operands.ReceiverOf(call) is { } receiver
            ? ReferenceReceivers.Temporary(call) ?? Referent(receiver, locals)
            : null;
    }

    private static string? HeldReceiver(InvocationExpression call, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return call.Signature is { ClrReceiver: { IsRef: false, IsScoped: true } } ? null : Held(Operands.ReceiverOf(call), locals);
    }

    private static IEnumerable<string?> Lent(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        foreach(var input in ArgumentInput.Bind(arguments, parameters))
        {
            var modifier = input.Modifier;
            if(modifier is { IsRef: true, IsScoped: false })
            {
                yield return Referent(input.Source, locals);
            }

            if(modifier is { IsRef: true } or { IsScoped: false })
            {
                yield return Held(input.Source, locals);
            }
        }
    }

    private static string? Narrowest(IReadOnlyList<string?> origins)
    {
        return origins.FirstOrDefault(origin => origin is not null);
    }

    private static string Receiver(IMistType owner)
    {
        return $"the receiver 'this' of struct '{TypeDisplay.Mist(owner)}'";
    }

    internal static bool IsSpan(IMistType type)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition.FullyQualifiedName: var name }
            && (name == WellKnownTypes.Span.FullyQualifiedName || name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName);
    }
}