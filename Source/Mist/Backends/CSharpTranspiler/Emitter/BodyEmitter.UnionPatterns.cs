using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    // Testing through the accessor keeps the payload binding in scope in the enclosing condition.
    private static void EmitUnionNarrowing(
        IsPatternExpression isPattern, Pattern pattern, UnionType union, IReadOnlyList<SlotCapture> owned, CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(IsUnionCombination(pattern, union))
        {
            var bound = TemporaryName();
            writer.Append("(");
            EmitSubExpression(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            writer.Append($" is var {bound}");
            using var prelude = EmitPrelude(owned, " && ", writer, diagnostics);
            writer.Append($" && {RenderUnionCondition(pattern, bound, union, diagnostics)})");
            return;
        }

        if(pattern is CatchAllPattern)
        {
            EmitSubExpression(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            writer.Append(" is ");
            EmitPattern(pattern, 0, hoisted: null, writer, diagnostics);
            return;
        }

        var alternatives = HasTupleSlotAlternatives(pattern);
        var constituent = PatternConstituent(pattern);
        if(!alternatives && constituent is null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, isPattern.Node, null, DiagnosticSnapshot.Type(union, union.Name));
            writer.Append($"/* unsupported: pattern against union {union.Name} */");
            return;
        }

        var accessor = alternatives ? "" : $".{UnionCarrierNames.TestAccessor(TypeNameEmitter.Closed(constituent!), union)}";
        var carrier = alternatives ? union : null;

        if(owned.Count > 0)
        {
            writer.Append("(");
            EmitSubExpression(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            var bound = TemporaryName();
            writer.Append($" is var {bound}");
            using var prelude = EmitPrelude(owned, " && ", writer, diagnostics);
            var (narrowed, tests) = RenderPattern(pattern, diagnostics, carrier);
            writer.Append($" && {bound}{accessor} is {narrowed}");
            EmitHoistedTests(tests, " && ", writer, diagnostics);
            writer.Append(")");
            return;
        }

        var (text, hoisted) = RenderPattern(pattern, diagnostics, carrier);

        if(hoisted.Count > 0)
        {
            writer.Append("(");
        }

        EmitSubExpression(isPattern.Scrutinee, PrefixPrecedence, writer, diagnostics);
        writer.Append($"{accessor} is {text}");

        if(hoisted.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    private static void EmitUnionArmPattern(
        Pattern pattern, UnionType union, List<HoistedTest> hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(IsUnionCombination(pattern, union))
        {
            var bound = TemporaryName();
            writer.Append($"var {bound}");
            hoisted.Add(new HoistedTest(RenderUnionCondition(pattern, bound, union, diagnostics)));
            return;
        }

        if(pattern is CatchAllPattern)
        {
            EmitPattern(pattern, 0, hoisted: null, writer, diagnostics);
            return;
        }

        if(PatternTypeTest(pattern) is { TupleSlotConstituents.Count: > 1 } tupleTest)
        {
            EmitTupleSlotAlternatives(tupleTest, pattern as PropertyPattern, union, hoisted, writer, diagnostics);
            return;
        }

        if(PatternConstituent(pattern) is not { } constituent)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, pattern.Node, null, DiagnosticSnapshot.Type(union, union.Name));
            writer.Append($"var _ /* unsupported: pattern against union {union.Name} */");
            return;
        }

        writer.Append($"{{ {UnionCarrierNames.TestAccessor(TypeNameEmitter.Closed(constituent), union)}: ");
        EmitPattern(pattern, 0, hoisted, writer, diagnostics);
        writer.Append(" }");
    }

    private static bool HasTupleSlotAlternatives(Pattern pattern)
    {
        return PatternTypeTest(pattern) is { TupleSlotConstituents.Count: > 1 };
    }

    private static bool IsUnionCombination(Pattern pattern, UnionType union)
    {
        return pattern is NegatedPattern or DisjunctionPattern
            && (ContainsTupleSlotAlternatives(pattern) || UnionStorage.Members(union).Count < union.Constituents.Count
                || UnionStorage.DistinguishesPurity(union) || UnionEntry.HasCoincidentEntries(union) || UnionStorage.HasSiblingClosings(union))
            && CanRenderUnionCondition(pattern);
    }

    private static bool ContainsTupleSlotAlternatives(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => ContainsTupleSlotAlternatives(negated.Operand),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ContainsTupleSlotAlternatives),
            ConjunctionPattern conjunction => conjunction.Operands.Any(ContainsTupleSlotAlternatives),
            _ => HasTupleSlotAlternatives(pattern),
        };
    }

    private static bool CanRenderUnionCondition(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => CanRenderUnionCondition(negated.Operand),
            DisjunctionPattern disjunction => disjunction.Operands.All(CanRenderUnionCondition),
            ConjunctionPattern conjunction => conjunction.Operands.All(CanRenderUnionCondition),
            CatchAllPattern => true,
            _ => HasTupleSlotAlternatives(pattern) || PatternConstituent(pattern) is not null,
        };
    }

    private static string RenderUnionCondition(Pattern pattern, string value, UnionType union, DiagnosticBag diagnostics)
    {
        return pattern switch
        {
            NegatedPattern negated => $"!({RenderUnionCondition(negated.Operand, value, union, diagnostics)})",
            DisjunctionPattern disjunction => $"({string.Join(" || ", disjunction.Operands.Select(operand => RenderUnionCondition(operand, value, union, diagnostics)))})",
            ConjunctionPattern conjunction => $"({string.Join(" && ", conjunction.Operands.Select(operand => RenderUnionCondition(operand, value, union, diagnostics)))})",
            _ when HasTupleSlotAlternatives(pattern) => RenderPatternCondition(pattern, value, diagnostics, union),
            _ when PatternConstituent(pattern) is { } constituent
                => RenderPatternCondition(pattern, $"{value}.{UnionCarrierNames.TestAccessor(TypeNameEmitter.Closed(constituent), union)}", diagnostics),
            _ => RenderPatternCondition(pattern, value, diagnostics),
        };
    }

    private static IMistType? PatternConstituent(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern typeTest => typeTest.Constituent,
            PropertyPattern property => property.TypeTest?.Constituent,
            TuplePattern tuple => tuple.Constituent,
            _ => null,
        };
    }
}