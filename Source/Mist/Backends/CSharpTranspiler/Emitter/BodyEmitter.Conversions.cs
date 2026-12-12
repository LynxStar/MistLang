using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitLocalRead(LocalReferenceExpression local, CSharpWriter writer)
    {
        writer.Append(LocalNames.Of(local.Local));

        if(TaggedOptional.Narrows(local))
        {
            writer.Append(".WithoutVoid()");
        }
        else if(local.IsNarrowed && OptionalUnion.IsOptional(TypeNameEmitter.Closed(local.Local.Type))
            && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(local.Type)))
        {
            writer.Append(".Value");
        }
    }

    /// <summary>
    /// The operand is emitted ONCE in every form, which is what makes a side-effecting one safe. C#'s two
    /// runtime-checked spellings each bind what they tested -- <c>as</c> answers the value or null, an
    /// <c>is</c> pattern binds it -- so neither wants the operand again. The carrier's narrowing accessor
    /// exposes the held value as the constituent, and a refinement checks its predicate on that value.
    /// <para>
    /// Two spellings rather than one because C#'s <c>as</c> demands a reference or nullable target, so a
    /// value target goes through a pattern instead. <see cref="TypeNameEmitter.IsValueKind"/> decides,
    /// being the same authority that spells the optional this produces. A target whose spelling drops a
    /// length takes the pattern too, <c>as</c> being able to test only the spelling; see
    /// <see cref="ErasedShape"/>.
    /// </para>
    /// </summary>
    private static void EmitAs(
        AsExpression asExpression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(asExpression.Kind is AsConversionKind.Identity)
        {
            EmitExpression(asExpression.Operand, writer, diagnostics);
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening
            && UnknownUnions.Widens(asExpression.Operand.Type, asExpression.TargetType))
        {
            writer.Append(UnknownUnions.Widening(asExpression.Operand.Type, asExpression.TargetType, Render(asExpression.Operand, diagnostics))!);
            return;
        }

        var target = TypeNameEmitter.EmitUnannotated(asExpression.TargetType);

        if(asExpression.Kind is AsConversionKind.Widening && UnionEntry.Factory(asExpression.Operand.Type, asExpression.TargetType) is { } entry)
        {
            writer.Append($"{entry}({Render(asExpression.Operand, diagnostics)})");
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening)
        {
            writer.Append($"(({target})");
            EmitSubExpression(asExpression.Operand, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(asExpression.Kind is AsConversionKind.UnionExtraction)
        {
            ReportUnboundRefinement(asExpression.TargetType, asExpression.Refinement, asExpression.Node, diagnostics);
        }

        var accessor = asExpression.Constituent is { } constituent && TypeNameEmitter.Closed(asExpression.Operand.Type) is UnionType carrier
            ? $".{UnionCarrierNames.NarrowingAccessor(TypeNameEmitter.Closed(constituent), carrier)}"
            : null
            ;

        var checkedAtRuntime = accessor is null
            || asExpression.Refinement is not null
            || (asExpression.Constituent is { } narrowedTo ? TypeNameEmitter.Closed(narrowedTo).FullyQualifiedName : null)
                != TypeNameEmitter.Closed(asExpression.TargetType).FullyQualifiedName
            ;

        if(checkedAtRuntime)
        {
            writer.Append("(");
        }

        EmitSubExpression(
            asExpression.Operand,
            accessor is null ? RelationalPrecedence : PrefixPrecedence,
            writer,
            diagnostics);

        if(accessor is not null)
        {
            writer.Append(accessor);
        }

        if(!checkedAtRuntime)
        {
            return;
        }

        var tested = TestedType(asExpression.TargetType, asExpression.Node, diagnostics);
        var bound = $"__as{asExpression.Node.Span.Start}";

        if(asExpression.Refinement is { } refinement)
        {
            var condition = RenderPatternCondition(refinement, bound, diagnostics);
            writer.Append($" is {tested} {bound} && {condition} ? {bound} : default({TypeNameEmitter.EmitOptional(asExpression.TargetType)}))");
            return;
        }

        if(!TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(asExpression.TargetType))
            && ErasedShape.Members(asExpression.TargetType).Count == 0)
        {
            writer.Append($" as {target})");
            return;
        }

        writer.Append($" is {tested} {bound} ? {bound} : default({TypeNameEmitter.EmitOptional(asExpression.TargetType)}))");
    }

    private static void ReportUnboundRefinement(IMistType target, Pattern? predicate, SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(target is RefinedType refined && predicate is null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnboundRefinementPredicate, node, null,
                DiagnosticSnapshot.Type(refined, refined.Name), DiagnosticSnapshot.Type(refined.BaseType, refined.BaseType.Name));
        }
    }

    internal static void EmitCoerced(
        Expression expression, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics, IMistType? entered = null)
    {
        if(DelegateLowering.NeedsConstruction(expression.Type, target))
        {
            var source = Render(expression, diagnostics);
            var bare = expression is LambdaExpression { UnionCarrierDelegateType: null }
                || (expression is FunctionReferenceExpression reference && !RespelledGroups.Applies(reference));
            writer.Append($"new {TypeNameEmitter.Emit(target!)}({(bare ? source : $"({source}).Invoke")})");
            return;
        }

        EmitEntering(expression, entered ?? target, writer, diagnostics);
    }

    private static void EmitPinnedArgument(
        Expression argument, IMistType target, string pinned, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"(({pinned})");

        switch(argument)
        {
            case TupleLiteralExpression:
                EmitCoerced(argument, target, writer, diagnostics);
                break;

            case LambdaExpression:
                writer.Append("(");
                EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
                writer.Append(")");
                break;

            default:
                EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
                break;
        }

        writer.Append(")");
    }

    [ThreadStatic]
    private static (TupleLiteralExpression Literal, IReadOnlyList<IMistType> Slots)? enteringTuple;

    internal static void EmitEntering(
        Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(value is TupleLiteralExpression { UnionEntry: not null })
        {
            EmitExpression(value, writer, diagnostics);
            return;
        }

        if(UnknownUnions.Entering(value, slot, "") is not null)
        {
            writer.Append(UnknownUnions.Entering(value, slot, Render(value, diagnostics))!);
            return;
        }

        if(UnionEntry.Unwrapped(value.Type, slot) is { } underlying)
        {
            var through = UnionEntry.Factory(underlying, slot);
            writer.Append($"{through}(({TypeNameEmitter.Emit(underlying)})");
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(UnionEntry.Factory(value.Type, slot) is { } factory)
        {
            writer.Append($"{factory}(");
            EmitExpression(value, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(value is not TupleLiteralExpression && UnionEntry.Decomposed(value.Type, slot, "") is not null)
        {
            var bound = TemporaryName();
            writer.Append("(");
            EmitSubExpression(value, RelationalPrecedence, writer, diagnostics);
            writer.Append($" is var {bound} ? {UnionEntry.Decomposed(value.Type, slot, bound)} : default)");
            return;
        }

        if(value is not TupleLiteralExpression tuple
            || TypeNameEmitter.TupleSlots(slot) is not { } elements || elements.Count != tuple.Elements.Count)
        {
            EmitExpression(value, writer, diagnostics);
            return;
        }

        var enclosing = enteringTuple;
        enteringTuple = (tuple, elements);

        try
        {
            EmitExpression(value, writer, diagnostics);
        }
        finally
        {
            enteringTuple = enclosing;
        }
    }

    private static void EmitTupleLiteral(
        TupleLiteralExpression tupleLiteral,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IReadOnlyList<IMistType>? slots)
    {
        if(tupleLiteral.UnionEntry is { } entry)
        {
            var factory = UnionEntry.Factory(entry.Constituent, entry.Target);
            writer.Append(factory is not null ? $"{factory}(" : $"(({TypeNameEmitter.Emit(entry.Constituent)})");
        }

        writer.Append("(");

        for(var i = 0; i < tupleLiteral.Elements.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(tupleLiteral.ElementNames.Count > i && tupleLiteral.ElementNames[i] is { } name)
            {
                writer.Append($"{IdentifierSpelling.Of(name)}: ");
            }

            EmitCoerced(tupleLiteral.Elements[i], slots?[i], writer, diagnostics);
        }

        writer.Append(")");

        if(tupleLiteral.UnionEntry is not null)
        {
            writer.Append(")");
        }
    }
}