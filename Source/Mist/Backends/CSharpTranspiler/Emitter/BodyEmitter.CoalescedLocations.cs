using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static string EmitPresentLocation(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        if(ReachedField(coalesce, readOnly) is { } reached)
        {
            var holder = TemporaryName();
            if(HoldsValuePayload(reached.Receiver))
            {
                LifetimeLowering.RequireRuntime();
                writer.Append(readOnly ? $"{TypeNames.Of("MistOwnership")}.PresentReadonlyPayload(in " : $"{TypeNames.Of("MistOwnership")}.PresentPayload(ref ");
                EmitLocation(reached.Receiver, writer, diagnostics, readOnly);
                writer.Append($") is {{ IsEmpty: false }} {holder}");
                return $"{holder}[0].{IdentifierSpelling.Of(TupleMemberNames.For(reached))}";
            }

            EmitSubExpression(reached.Receiver, PostfixPrecedence, writer, diagnostics);
            writer.Append($" is {{ }} {holder}");
            return $"{holder}.{IdentifierSpelling.Of(TupleMemberNames.For(reached))}";
        }

        if(SelectedOptionalPayload(coalesce.Left) is { } payload)
        {
            var loan = new CSharpWriter();
            if(EmitSelectedOptional(coalesce.Left, payload, readOnly, loan, diagnostics))
            {
                var lent = TemporaryName();
                writer.Append($"({loan}) is var {lent} && {lent}.Value is not null");
                return $"{lent}.Member";
            }
        }

        var left = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Left.Type));
        var result = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Type));
        var unwrap = !OptionalUnion.IsOptional(result)
            && OptionalUnion.InnerType(left) is { } inner && TypeNameEmitter.IsValueKind(inner);
        var present = TemporaryName();
        LifetimeLowering.RequireRuntime();
        var helper = (unwrap, readOnly) switch
        {
            (true, true) => "PresentReadonlyPayload(in ",
            (true, false) => "PresentPayload(ref ",
            (false, true) => "PresentReadonlyLocation(in ",
            (false, false) => "PresentLocation(ref ",
        };
        writer.Append($"{TypeNames.Of("MistOwnership")}.{helper}");
        EmitLocation(coalesce.Left, writer, diagnostics, readOnly);
        writer.Append($") is {{ IsEmpty: false }} {present}");
        return $"{present}[0]";
    }

    private static MemberAccessExpression? ReachedField(CoalesceExpression coalesce, bool readOnly)
    {
        var result = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Type));
        return UnitHoisting.Substitution(coalesce.Left) is null
            && Operands.Unwrapped(coalesce.Left) is MemberAccessExpression
            {
                IsConditional: true, Member: FieldResult { Field: { Modifiers.IsStatic: false } field }, Receiver: var receiver,
            } access
            && (readOnly || WritableField(field, access, receiver))
            && !OptionalUnion.IsOptional(result)
            && OptionalUnion.InnerType(Requirement.Unrefined(TypeNameEmitter.Closed(access.Type))) is { } payload
            && SameLocationType(payload, result)
            && !OptionalUnion.IsOptional(Requirement.Unrefined(TypeNameEmitter.Closed(field.Type)))
            && Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type)) is var holder
            && (TypeNameEmitter.IsReferenceKind(OptionalUnion.InnerType(holder) ?? holder) || (HoldsValuePayload(receiver) && IsDirectLocation(receiver)))
            ? access
            : null;
    }

    private static bool HoldsValuePayload(Expression receiver)
    {
        return OptionalUnion.InnerType(Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type))) is { } payload
            && TypeNameEmitter.IsValueKind(payload);
    }

    private static void EmitCoalescedLocation(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        writer.Append("(");
        var present = EmitPresentLocation(coalesce, writer, diagnostics, readOnly);
        writer.Append($" ? ref {present} : ref ");
        EmitLocation(coalesce.Right, writer, diagnostics, readOnly);
        writer.Append(")");
    }
}