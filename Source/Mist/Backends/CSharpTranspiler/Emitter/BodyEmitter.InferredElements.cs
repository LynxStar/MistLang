using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IReadOnlyList<Expression>? inferredElements;

    [ThreadStatic]
    private static IReadOnlyList<Expression>? untargeted;

    private static SpelledScope SpellingSlots(Expression element)
    {
        var scope = new SpelledScope(inferredElements, untargeted);
        inferredElements = [.. Operands.Selected(element)];
        return scope;
    }

    private static SpelledScope? SpellingResults(LambdaExpression lambda)
    {
        if(!IsInferredElement(lambda) || !AnonymousReach.Mentions(lambda.Type))
        {
            return null;
        }

        var results = lambda.Body is { } body ? LambdaBinder.Returns(body).Select(returned => returned.Value).OfType<Expression>() : [lambda.Result!];
        var scope = new SpelledScope(inferredElements, untargeted);
        inferredElements = [.. results.SelectMany(Operands.Selected)];
        return scope;
    }

    private static SpelledScope WithoutTarget(Expression value)
    {
        var scope = new SpelledScope(inferredElements, untargeted);
        untargeted = [.. Operands.Selected(value)];
        return scope;
    }

    private static bool IsUntargeted(TupleLiteralExpression tuple)
    {
        return (tuple.ContextualSlots is null && AnonymousReach.Mentions(tuple.Type)) || untargeted?.Any(value => ReferenceEquals(value, tuple)) == true;
    }

    /// <summary>
    /// What gives a function a type of its own, which C# infers for none inside a tuple or an anonymous object. A
    /// function type over an anonymous one has no name to cast to, so an array of one infers it.
    /// </summary>
    private static (string Opening, string Closing)? Typed(Expression part, IMistType type)
    {
        return !Operands.Selected(part).Any(leaf => leaf is LambdaExpression or FunctionReferenceExpression) ? null
            : !AnonymousReach.Mentions(type) ? ($"(({TypeNameEmitter.Emit(type)})(", "))")
            : part is LambdaExpression ? ("new[] { ", " }[0]")
            : null;
    }

    private static bool IsTypeless(SwitchExpression choice)
    {
        return AnonymousReach.Mentions(choice.Type) && Operands.Selected(choice).All(leaf => leaf is LambdaExpression);
    }

    private static bool IsInferredElement(Expression value)
    {
        return inferredElements?.Any(element => ReferenceEquals(element, value)) == true;
    }

    /// <summary>
    /// The cast that gives a tuple's part the type of its slot where C# infers the tuple's type from its parts: a part
    /// of another type would otherwise give an array literal over an anonymous type an element type of its own.
    /// </summary>
    private static (string Opening, string Closing)? SlotCast(Expression part, IMistType? slot)
    {
        var written = part is ImplicitConversionExpression conversion ? conversion.Operand.Type : part.Type;
        return slot is null || AnonymousReach.Mentions(slot) || (written.FullyQualifiedName == slot.FullyQualifiedName && part is not VoidLiteralExpression)
            ? null
            : ($"(({TypeNameEmitter.Emit(slot)})(", "))");
    }

    private static bool EmitRebuilt(Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var tuple = value is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : value;
        if(slot is null || tuple is TupleLiteralExpression || !IsInferredElement(tuple) || !Rebuilds(tuple.Type, slot))
        {
            return false;
        }

        var bound = TemporaryName();
        writer.Append($"({RenderAt(tuple, RelationalPrecedence, diagnostics)} is var {bound} ? {Rebuilt(tuple.Type, slot, bound)} : default)");
        return true;
    }

    private static bool Rebuilds(IMistType from, IMistType slot)
    {
        return AnonymousReach.Mentions(slot) && !ConversionRelation.IsIdentity(from, slot)
            && TypeNameEmitter.TupleSlots(from) is { Count: > 1 } given && TypeNameEmitter.TupleSlots(slot) is { } wanted && given.Count == wanted.Count
            && given.Zip(wanted).Any(part => IsRespelled(part.First, part.Second) || Rebuilds(part.First, part.Second));
    }

    private static bool IsRespelled(IMistType from, IMistType slot)
    {
        return !AnonymousReach.Mentions(slot) && from.FullyQualifiedName != slot.FullyQualifiedName;
    }

    private static string Rebuilt(IMistType from, IMistType slot, string read)
    {
        if(Rebuilds(from, slot))
        {
            var parts = TypeNameEmitter.TupleSlots(from)!.Zip(TypeNameEmitter.TupleSlots(slot)!, (part, wanted) => (part, wanted));
            return $"({string.Join(", ", parts.Select((pair, i) => Rebuilt(pair.part, pair.wanted, $"{read}.Item{i + 1}")))})";
        }

        return IsRespelled(from, slot) ? $"({TypeNameEmitter.Emit(slot)})({UnionEntry.Element(from, slot, read) ?? read})" : read;
    }

    private sealed class SpelledScope(IReadOnlyList<Expression>? elements, IReadOnlyList<Expression>? values) : IDisposable
    {
        public void Dispose()
        {
            inferredElements = elements;
            untargeted = values;
        }
    }
}