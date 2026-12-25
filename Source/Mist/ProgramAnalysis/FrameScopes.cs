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
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } or PropertyResult { Property.Modifiers.IsStatic: false } } access
                => Held(access.Receiver, locals),
            ExtensionPropertyAccessExpression extension => Held(extension.Receiver, locals),
            InvocationExpression call when RefStructs.Is(call.Type)
                => Narrowest([LentReceiver(call, locals), HeldReceiver(call, locals), .. Lent(call.Arguments, call.Parameters, locals)]),
            NewExpression creation when RefStructs.Is(creation.Type)
                => Narrowest([.. Lent(creation.Arguments, creation.Constructor?.ParametersList, locals),
                    .. creation.Initializer.Select(entry => Held(entry.Value, locals))]),
            BinaryExpression { Operator: { } op } binary when RefStructs.Is(binary.Type)
                => Narrowest([.. Lent([binary.Left, binary.Right], op.ParametersList, locals)]),
            UnaryExpression { Operator: { } op } unary when RefStructs.Is(unary.Type)
                => Narrowest([.. Lent([unary.Operand], op.ParametersList, locals)]),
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
        return expression switch
        {
            LocalReferenceExpression { Local: { Parameter: { } parameter } local } => parameter.Modifier.IsRef ? null : $"parameter '{local.Name}'",
            LocalReferenceExpression { Local: { IsRef: true } local } => locals.TryGetValue(local, out var frame) ? frame.Referent : null,
            LocalReferenceExpression { Local: var local } => $"local '{local.Name}'",
            ThisExpression self => OwnedTypes.IsValue(self.Type) ? Receiver(self.Type) : "'this'",
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: { } owner } } when OwnedTypes.IsValue(owner) => Receiver(owner),
            BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false, DeclaringType: { } owner } } when OwnedTypes.IsValue(owner) => Receiver(owner),
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } access
                when OwnedTypes.IsValueHolder(access.Receiver.Type) => Referent(access.Receiver, locals),
            IndexExpression index when IsSpan(index.Receiver.Type) => Value(index.Receiver, locals),
            IndexExpression { Indexer: { Modifiers.IsRef: true } indexer } index
                => Narrowest([Held(index.Receiver, locals), .. Lent([index.Index], indexer.ParametersList, locals)]),
            InvocationExpression { Signature.Modifiers.IsRef: true } call
                => Narrowest([LentReceiver(call, locals), HeldReceiver(call, locals), .. Lent(call.Arguments, call.Parameters, locals)]),
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } } access => Held(access.Receiver, locals),
            ImplicitConversionExpression { Operator: null } conversion => Referent(conversion.Operand, locals),
            _ => null,
        };
    }

    public static (string Where, string Why)? Destination(Expression target, IReadOnlyDictionary<LocalVariable, LocalFrame> locals)
    {
        return target switch
        {
            LocalReferenceExpression { Local: { Parameter: not null } local } => ($"parameter '{local.Name}'", "a parameter's value belongs to the caller"),
            LocalReferenceExpression { Local: var local } when locals.TryGetValue(local, out var frame) && frame.Value is not null => null,
            LocalReferenceExpression { Local: { IsRef: true } local }
                => ($"the storage '{local.Name}' refers to", "that storage was not declared from a stack-bound value, so what it holds may leave the method"),
            LocalReferenceExpression { Local: var local }
                => ($"local '{local.Name}'", $"'{local.Name}' was not declared from a stack-bound value, so what it holds may leave the method"),
            ThisExpression => ("'this'", "the receiver belongs to the caller"),
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field } => ($"field '{field.Name}' of 'this'", "the receiver belongs to the caller"),
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsStatic: false } field } } access
                when RefStructs.Is(access.Receiver.Type) && Destination(access.Receiver, locals) is { } holder
                => ($"field '{field.Name}' of {holder.Where}", holder.Why),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } } access
                when RefStructs.Is(access.Receiver.Type) && Destination(access.Receiver, locals) is { } holder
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
        for(var i = 0; i < arguments.Count; i++)
        {
            var modifier = parameters is not null && i < parameters.Count ? parameters[i].Modifier : default;
            if(modifier is { IsRef: true, IsScoped: false })
            {
                yield return Referent(arguments[i], locals);
            }

            if(modifier is { IsRef: true } or { IsScoped: false })
            {
                yield return Held(arguments[i], locals);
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