using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static IReadOnlyList<Expression>? inferredElements;

    private static SpelledScope SpellingSlots(Expression element)
    {
        var outer = inferredElements;
        inferredElements = [.. Operands.Selected(element)];
        return new SpelledScope(outer);
    }

    private static bool IsInferredElement(Expression value)
    {
        return inferredElements?.Any(element => ReferenceEquals(element, value)) == true;
    }

    /// <summary>
    /// The cast that gives a tuple's part the type of its slot where C# infers the tuple's type from its parts: a part
    /// of another type would otherwise give an array literal over an anonymous type an element type of its own.
    /// </summary>
    private static string? SlotCast(Expression part, IMistType? slot)
    {
        var written = part is ImplicitConversionExpression conversion ? conversion.Operand.Type : part.Type;
        return slot is null || AnonymousReach.Mentions(slot) || written.FullyQualifiedName == slot.FullyQualifiedName
            ? null
            : $"({TypeNameEmitter.Emit(slot)})";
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

    private sealed class SpelledScope(IReadOnlyList<Expression>? outer) : IDisposable
    {
        public void Dispose()
        {
            inferredElements = outer;
        }
    }
}