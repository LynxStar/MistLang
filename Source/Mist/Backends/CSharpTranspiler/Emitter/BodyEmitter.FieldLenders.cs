using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitAsyncProjectedField(LenderPlan.FieldProjection field, IMistType payload, CSharpWriter writer,
        DiagnosticBag diagnostics, bool resumable)
    {
        var selected = TemporaryName();
        var type = OptionalLocationType(payload);
        var factory = SameLocationType(field.FieldType, payload) ? "FromStandalone" : "FromOptional";
        writer.Append("((");
        EmitAsyncFieldOwner(field, selected, writer, diagnostics, resumable);
        writer.Append($"{type}.{factory}(() => ref {ProjectField(field, selected)})");
        writer.Append(field.Access.IsConditional ? $" : {type}.HoldOptional(default))" : " : null!)");
    }

    private static void EmitStackProjectedField(LenderPlan.FieldProjection field, IMistType payload, bool readOnly, CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        var type = BorrowedCarrier.OptionalType(payload, readOnly);
        var direction = readOnly ? "in" : "ref";
        if(!field.Access.IsConditional)
        {
            writer.Append($"new {type}({direction} ");
            EmitProjectedFieldLocation(field, readOnly, writer, diagnostics);
            writer.Append(")");
            return;
        }

        var selected = TemporaryName();
        writer.Append("((");
        if(field.Receiver is { } owner)
        {
            EmitStackOptionalPayload(owner, field.Owner, readOnly, writer, diagnostics);
            writer.Append($") is var {selected} && {selected}.Value is not null ? ");
        }
        else
        {
            EmitExpression(field.Access.Receiver, writer, diagnostics);
            writer.Append($") is {{ }} {selected} ? ");
        }

        writer.Append($"new {type}({direction} {ProjectField(field, selected)}) : new {type}({direction} ");
        EmitAbsentPayloadLocation(payload, writer);
        writer.Append("))");
    }

    private static void EmitProjectedFieldLocation(LenderPlan.FieldProjection field, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(field.Receiver is null)
        {
            writer.Append(ProjectField(field, RenderAt(field.Access.Receiver, PostfixPrecedence, diagnostics)));
            return;
        }

        var receiver = new CSharpWriter();
        EmitStackOptionalPayload(field.Receiver, field.Owner, readOnly, receiver, diagnostics);
        writer.Append(ProjectField(field, $"({receiver})"));
    }

    private static void EmitProjectedFieldOperand(LenderPlan.FieldProjection field, CSharpWriter writer, DiagnosticBag diagnostics, bool resumable)
    {
        var selected = TemporaryName();
        writer.Append("((");
        EmitAsyncFieldOwner(field, selected, writer, diagnostics, resumable);
        var type = TypeNameEmitter.EmitInferable(field.FieldType);
        var ownership = TypeNames.Of("MistOwnership");
        writer.Append($"({ownership}.LoanLocation<{type}>)(() => ref {ProjectField(field, selected)}) : null!)");
    }

    private static void EmitAsyncFieldOwner(LenderPlan.FieldProjection field, string selected, CSharpWriter writer, DiagnosticBag diagnostics, bool resumable)
    {
        if(field.Receiver is { } owner)
        {
            EmitOptionalLocation(owner, field.Owner, writer, diagnostics, resumable);
            writer.Append(field.Access.IsConditional ? $").WhenPresent() is {{ }} {selected} ? " : $") is var {selected} ? ");
            return;
        }

        writer.Append(RenderAt(field.Access.Receiver, CoalescePrecedence + 1, diagnostics));
        writer.Append(field.Access.IsConditional
            ? $") is {{ }} {selected} ? "
            : $" ?? throw new {TypeNames.Of("System.NullReferenceException")}()) is var {selected} ? ");
    }

    private static string ProjectField(LenderPlan.FieldProjection field, string selected)
    {
        var access = field.Access;
        var receiver = field.Receiver is null ? selected : $"{selected}.Member";
        var owner = new LocalReferenceExpression(access.Node, new LocalVariable("", field.Owner));
        var direct = new MemberAccessExpression(access.Node, owner, access.MemberName, field.FieldType, member: access.Member);
        return UnsafeReach.Access(direct, () => receiver) ?? $"{receiver}.{IdentifierSpelling.Of(TupleMemberNames.For(access))}";
    }
}