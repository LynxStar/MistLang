using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Whether the closing in force leaves no <c>void</c> in a type whose type parameter could have brought one. Mist admits
    /// <c>??</c> on such a type for the closings that bring it, and the operand is its own answer under the others, where C#
    /// has no <c>??</c> to write.
    /// </summary>
    internal static bool IsClosedPresent(IMistType written)
    {
        var closed = Requirement.Unrefined(TypeNameEmitter.Closed(written));

        return Requirement.Unrefined(written) is TypeParameter or UnionType
            && EmittedType.NullableValue(closed) is null
            && (closed is UnionType ? !OptionalUnion.ContainsVoid(closed) : closed is not TypeParameter && !OptionalUnion.IsVoid(closed) && TypeNameEmitter.IsValueKind(closed));
    }

    private static void EmitCoalesce(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(IsClosedPresent(coalesce.Left.Type))
        {
            writer.Append("(");
            EmitEntering(coalesce.Left, coalesce.Type, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(TaggedOptional.VoidArm(coalesce.Left.Type) is not null)
        {
            var present = TemporaryName();
            writer.Append("(");
            EmitCoalesceTest(coalesce.Left, present, writer, diagnostics);
            writer.Append($" ? {CoalescedPresent(coalesce, present)} : ");
            EmitEntering(coalesce.Right, coalesce.Type, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(!EmitCoalescedView(coalesce.Left, writer, diagnostics))
        {
            EmitSubExpression(coalesce.Left, CoalescePrecedence + 1, writer, diagnostics);
        }

        writer.Append(" ?? ");
        EmitFallback(coalesce, writer, diagnostics);
    }

    private static bool EmitCoalescedView(Expression left, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnknownUnions.ReadingView(left) is not var (opening, closing))
        {
            return false;
        }

        writer.Append(opening);
        EmitSubExpression(left, PrefixPrecedence, writer, diagnostics);
        writer.Append(closing);
        return true;
    }

    internal static void EmitCoalesceTest(Expression left, string? present, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!EmitCoalescedView(left, writer, diagnostics))
        {
            EmitLiftedCarrier(left, RelationalPrecedence, writer, diagnostics);
        }

        if(TaggedOptional.VoidArm(left.Type) is { } tag)
        {
            writer.Append(present is null ? $" is {{ Is{tag}: true }}" : $" is {{ Is{tag}: false }} {present}");
            return;
        }

        writer.Append(present is null ? " is null" : $" is {{ }} {present}");
    }

    internal static string CoalescedPresent(CoalesceExpression coalesce, string present)
    {
        return TaggedOptional.VoidArm(coalesce.Left.Type) is not null && TaggedOptional.VoidArm(coalesce.Type) is null
            ? $"{present}.WithoutVoid()"
            : present;
    }

    private static void EmitFallback(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var fallback = OptionalUnion.InnerType(Unaliased(TypeNameEmitter.Closed(coalesce.Left.Type))) ?? coalesce.Type;
        using var viewed = ThroughAncestor(coalesce.Right, fallback);

        if(EmitDelegateEntry(coalesce.Right, fallback, writer, diagnostics) || EmitReencoded(coalesce.Right, fallback, writer, diagnostics))
        {
            return;
        }

        if((EnteringChain(coalesce.Right.Type, fallback) ?? EnteringBase(coalesce.Right.Type, fallback) ?? UnknownUnions.Reading(coalesce.Right, fallback)) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(coalesce.Right, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return;
        }

        if(SlotPredicates.EnteringTuple(coalesce.Right, fallback) is not null)
        {
            EmitEntering(coalesce.Right, fallback, writer, diagnostics);
            return;
        }

        if(IsDecomposed(coalesce.Right, fallback))
        {
            writer.Append(RenderDecomposed(coalesce.Right, fallback, diagnostics));
            return;
        }

        EmitSubExpression(coalesce.Right, CoalescePrecedence, writer, diagnostics);
    }
}