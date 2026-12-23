using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    public static bool SelectsResult(Expression expression)
    {
        return current is { } reach && expression switch
        {
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression { IsConditional: true } access } call
                => !OptionalUnion.IsVoid(method.ReturnType) && !OptionalUnion.IsVoid(call.Type)
                    && !reach.Reaches(method.Modifiers.Accessibility, method.Modifiers.IsStatic, method.DeclaringType, access.Receiver.Type),
            AssignmentExpression assignment => reach.PresentReceiver(assignment) is not null,
            _ => false,
        };
    }

    public static string? ConditionalAssignment(AssignmentExpression assignment, DiagnosticBag diagnostics)
    {
        if(current is not { } reach || reach.PresentReceiver(assignment) is not { } payload)
        {
            return null;
        }

        var access = (MemberAccessExpression)assignment.Target;
        var present = new LocalVariable(Present(access.Node), payload);
        var (member, declared) = access.Member switch
        {
            FieldResult field => ((LookupResult)field, field.Field.Type),
            PropertyResult property => (property, property.Property.Type),
            _ => throw new InvalidOperationException($"ICE: '{access.MemberName}' is not storage."),
        };
        var slot = TypeSubstitution.ForMember(payload as ConstructedType, member, interner: null).Apply(declared, interner: null);
        var target = new MemberAccessExpression(access.Node, new LocalReferenceExpression(access.Receiver.Node, present), access.MemberName, slot, member: member);
        var store = new AssignmentExpression(assignment.Node, target, assignment.Value, assignment.Type, assignment.IsCoalescing);
        var receiver = BodyEmitter.RenderAt(access.Receiver, BodyEmitter.RelationalPrecedence, diagnostics);
        var stored = !assignment.IsCoalescing && member is PropertyResult { Property: var computed } && !IsAuto(computed)
            ? reach.Assigned(computed, payload, present.Name, slot, BodyEmitter.RenderAt(assignment.Value, BodyEmitter.PostfixPrecedence, diagnostics))
            : BodyEmitter.Render(store, diagnostics);

        return $"({receiver} is {{ }} {present.Name} ? ({TypeNameEmitter.Emit(access.Type)})({stored}) : null)";
    }

    private string Assigned(Property property, IMistType payload, string target, IMistType slot, string value)
    {
        var setter = accessors.Property(property, Owner(property.DeclaringType!, property.Modifiers.IsStatic, payload, result), isSetter: true);
        return $"{Assigned()}<{TypeNameEmitter.Emit(payload)}, {TypeNameEmitter.Emit(slot)}>({target}, {value}, (__t, __v) => {setter}(__t, __v))";
    }

    private string Assigned()
    {
        return accessors.Helper("Assigned", name =>
        [
            $"private static __T {name}<__TTarget, __T>(__TTarget target, __T value, {TypeNames.Of("System.Action")}<__TTarget, __T> set)",
            "{",
            "    set(target, value);",
            "    return value;",
            "}",
        ]);
    }

    /// <summary>
    /// The type a conditional write's receiver has once present, or null where no accessor is needed. A value payload
    /// is left out: matching it makes a copy, and the write would be lost with it.
    /// </summary>
    private IMistType? PresentReceiver(AssignmentExpression assignment)
    {
        if(assignment.Target is not MemberAccessExpression { IsConditional: true } access)
        {
            return null;
        }

        var reached = access.Member switch
        {
            FieldResult { Field: var field } => Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, access.Receiver.Type),
            PropertyResult { Property: var property } => Reaches(Narrowest(property), property.Modifiers.IsStatic, property.DeclaringType, access.Receiver.Type),
            _ => true,
        };
        var payload = access.BoundReceiverType ?? OptionalUnion.InnerType(TypeNameEmitter.Closed(access.Receiver.Type));

        return reached || payload is null || TypeNameEmitter.IsValueKind(payload) ? null : payload;
    }
}