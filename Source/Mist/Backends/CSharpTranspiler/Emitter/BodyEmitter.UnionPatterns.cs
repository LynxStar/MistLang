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
    private static void EmitUnionNarrowing(
        IsPatternExpression test, Pattern pattern, UnionType union, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        var hoisted = new List<HoistedTest>();
        var accessor = PatternConstituent(pattern);

        if(accessor is not null)
        {
            EmitPattern(pattern, 0, hoisted, scratch, diagnostics, matchCarrier: false);
        }
        else
        {
            EmitUnionArmPattern(pattern, union, hoisted, scratch, diagnostics, test.Node);
        }

        if(hoisted.Count > 0)
        {
            writer.Append("(");
        }

        EmitSubExpression(test.Scrutinee, accessor is null ? RelationalPrecedence : PrefixPrecedence, writer, diagnostics);

        if(accessor is not null)
        {
            writer.Append($".{UnionCarrierNames.NarrowingAccessor(TypeNameEmitter.Closed(accessor), union)}");
        }

        writer.Append($" is {scratch}");

        if(hoisted.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    private static void EmitUnionArmPattern(
        Pattern pattern, UnionType union, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics,
        SyntaxNode? diagnosticSite = null)
    {
        if(hoisted is not null && pattern is NegatedPattern or DisjunctionPattern
            && (BooleanPatternConditions.Requires(pattern) || TestsVoid(pattern)))
        {
            var bound = TemporaryName();
            writer.Append($"var {bound}");
            hoisted.Add(new HoistedTest(RenderUnionCondition(pattern, union, bound, diagnostics, diagnosticSite)));
            return;
        }

        switch(pattern)
        {
            case CatchAllPattern:
                EmitPattern(pattern, 0, hoisted, writer, diagnostics, matchCarrier: false);
                break;

            case NegatedPattern negated:
                writer.Append("not (");
                EmitUnionArmPattern(negated.Operand, union, hoisted: null, writer, diagnostics, diagnosticSite);
                writer.Append(")");
                break;

            case DisjunctionPattern disjunction:
                writer.Append("(");
                EmitList.Separated(disjunction.Operands, " or ", writer, operand =>
                    EmitUnionArmPattern(operand, union, hoisted: null, writer, diagnostics, diagnosticSite));
                writer.Append(")");
                break;

            case ConjunctionPattern conjunction:
                EmitUnionConjunction(conjunction, union, hoisted, writer, diagnostics, diagnosticSite);
                break;

            default:
                if(PatternConstituent(pattern) is { } constituent)
                {
                    OpenUnionPattern(constituent, union, writer);
                    EmitPattern(pattern, 0, hoisted, writer, diagnostics, matchCarrier: false);
                    writer.Append(" }");
                }
                else
                {
                    diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsupportedUnionPattern,
                        diagnosticSite ?? pattern.Node, null, DiagnosticSnapshot.Type(union, union.Name));
                    writer.Append("var _");
                }

                break;
        }
    }

    private static string RenderUnionCondition(
        Pattern pattern, UnionType union, string value, DiagnosticBag diagnostics, SyntaxNode? diagnosticSite)
    {
        switch(pattern)
        {
            case NegatedPattern negated:
                return $"!({RenderUnionCondition(negated.Operand, union, value, diagnostics, diagnosticSite)})";

            case DisjunctionPattern disjunction:
                var parts = disjunction.Operands.Select(operand => RenderUnionCondition(operand, union, value, diagnostics, diagnosticSite));
                return $"({string.Join(" || ", parts)})";

            default:
                var scratch = new CSharpWriter();
                var hoisted = new List<HoistedTest>();
                EmitUnionArmPattern(pattern, union, hoisted, scratch, diagnostics, diagnosticSite);
                EmitHoistedTests(hoisted, " && ", scratch, diagnostics);
                return $"({value} is {scratch})";
        }
    }

    // After a constituent test, the remaining conjunction operates on its narrowed value.
    private static void EmitUnionConjunction(
        ConjunctionPattern conjunction, UnionType union, List<HoistedTest>? hoisted, CSharpWriter writer,
        DiagnosticBag diagnostics, SyntaxNode? diagnosticSite)
    {
        var opened = false;
        EmitList.Separated(Conjuncts(conjunction), " and ", writer, operand =>
        {
            if(!opened && PatternConstituent(operand) is { } constituent)
            {
                OpenUnionPattern(constituent, union, writer);
                opened = true;
            }

            if(!opened)
            {
                EmitUnionArmPattern(operand, union, hoisted, writer, diagnostics, diagnosticSite);
            }
            else if(hoisted is not null && TestsVoid(operand))
            {
                // C# rejects a Void pattern on a statically narrowed value, even inside a negation.
                var value = TemporaryName();
                writer.Append($"var {value}");
                hoisted.Add(new HoistedTest(BooleanPatternConditions.Render(operand, value,
                    (pattern, subject) => IsVoidTest(pattern) ? $"((object){subject} is null or Standard.Void)"
                        : RenderPatternCondition(pattern, subject, diagnostics),
                    expression => Render(expression, diagnostics),
                    typeTest => TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics))));
            }
            else if(operand is CatchAllPattern { Binding: { } bound } && TypeNameEmitter.IsReferenceKind(bound.Type))
            {
                writer.Append($"{TypeNameEmitter.EmitAsPatternType(bound.Type)} {LocalNames.Designation(bound)}");
            }
            else
            {
                EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics, matchCarrier: false);
            }
        });

        if(opened)
        {
            writer.Append(" }");
        }
    }

    private static bool TestsVoid(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => TestsVoid(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Any(TestsVoid),
            DisjunctionPattern disjunction => disjunction.Operands.Any(TestsVoid),
            _ => IsVoidTest(pattern),
        };
    }

    private static bool IsVoidTest(Pattern pattern)
    {
        return pattern is TypeTestPattern { Constituent: null, Binding: null, TestsAbsence: false } test
            && OptionalUnion.IsVoid(test.NarrowedType);
    }

    private static IEnumerable<Pattern> Conjuncts(Pattern pattern)
    {
        return pattern is ConjunctionPattern conjunction ? conjunction.Operands.SelectMany(Conjuncts) : [pattern];
    }

    private static void OpenUnionPattern(IMistType constituent, UnionType union, CSharpWriter writer)
    {
        writer.Append($"{{ {UnionCarrierNames.NarrowingAccessor(TypeNameEmitter.Closed(constituent), union)}: ");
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

    private static UnionType? PatternUnion(Pattern pattern)
    {
        var input = pattern switch
        {
            TypeTestPattern typeTest => typeTest.UnionInput,
            PropertyPattern property => property.TypeTest?.UnionInput,
            TuplePattern tuple => tuple.CorrelatedInput,
            NegatedPattern or DisjunctionPattern => pattern.NarrowedType,
            ConjunctionPattern conjunction => conjunction.UnionInput,
            _ => null,
        };

        return input is not null ? UnknownUnions.Carrier(input) : null;
    }
}