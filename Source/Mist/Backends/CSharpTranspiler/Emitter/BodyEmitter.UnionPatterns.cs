using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitUnionNarrowing(
        IsPatternExpression test, Pattern pattern, UnionType union, IReadOnlyList<SlotCapture> owned, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        pattern = ClosedCarriers.Restated(pattern, matchedSubject);
        var scratch = new CSharpWriter();
        var hoisted = new List<HoistedTest>();
        var accessor = HasTupleSlotAlternatives(pattern) || ContainsPayloadUnion(pattern) ? null : PatternConstituent(pattern);

        if(accessor is not null)
        {
            using var subject = EntrySubject(accessor, union);
            EmitPattern(pattern, 0, hoisted, scratch, diagnostics, matchCarrier: false);
        }
        else
        {
            EmitUnionArmPattern(pattern, union, hoisted, scratch, diagnostics, test.Node);
        }

        if(hoisted.Count > 0 || owned.Count > 0)
        {
            writer.Append("(");
        }

        if(accessor is null || owned.Count > 0 || OptionalUnion.IsVoid(TypeNameEmitter.Closed(accessor)))
        {
            if(accessor is not null || !EmitStatically(test.Scrutinee, RelationalPrecedence, [], writer, diagnostics))
            {
                EmitLiftedCarrier(test.Scrutinee, accessor is null ? RelationalPrecedence : PrefixPrecedence, writer, diagnostics);
            }
        }
        else
        {
            EmitSubExpression(test.Scrutinee, PrefixPrecedence, writer, diagnostics);
        }

        var bound = owned.Count > 0 ? TemporaryName() : null;
        if(bound is not null)
        {
            writer.Append($" is var {bound}");
        }

        using var prelude = bound is null ? null : EmitPrelude(owned, " && ", writer, diagnostics);
        if(bound is not null)
        {
            writer.Append($" && {bound}");
        }

        if(accessor is not null)
        {
            writer.Append($".{TestedEntry(accessor, union)}");
        }

        writer.Append($" is {scratch}");

        if(hoisted.Count > 0 || owned.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    private static void EmitUnionArmPattern(
        Pattern pattern, UnionType union, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics,
        SyntaxNode? diagnosticSite = null)
    {
        pattern = ClosedCarriers.Restated(pattern, matchedSubject);
        if(hoisted is not null && ((pattern is TypeTestPattern payload && ResultPatterns.IsPayloadUnion(payload))
            || ClosedCarriers.Combines(pattern, matchedSubject)
            || (pattern is NegatedPattern or DisjunctionPattern
                && (BooleanPatternConditions.Requires(pattern, union, union) || BooleanPatternConditions.ContainsUnselectedVoid(pattern)
                    || IsUnionCombination(pattern, union) || ContainsPayloadUnion(pattern)))))
        {
            var bound = TemporaryName();
            writer.Append($"var {bound}");
            hoisted.Add(new HoistedTest(RenderUnionCondition(pattern, union, bound, diagnostics, diagnosticSite), ReadsSlot(pattern)));
            return;
        }

        switch(pattern)
        {
            case TypeTestPattern { TestsAbsence: true } when TaggedOptional.VoidArm(union) is { } tag:
                writer.Append($"{{ Is{tag}: true }}");
                break;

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
                if(hoisted is not null && PatternTypeTest(pattern) is { TupleSlotConstituents.Count: > 1 } tupleTest)
                {
                    EmitTupleSlotAlternatives(tupleTest, pattern as PropertyPattern, union, hoisted, writer, diagnostics);
                }
                else if(PatternConstituent(pattern) is { } constituent)
                {
                    OpenUnionPattern(constituent, union, writer);
                    using var subject = EntrySubject(constituent, union);
                    EmitPattern(pattern, 0, hoisted, writer, diagnostics, matchCarrier: false);
                    writer.Append(" }");
                }
                else if(hoisted is not null && ClosedCarriers.Holds(matchedSubject))
                {
                    var held = TemporaryName();
                    writer.Append($"var {held}");
                    using var subject = Subject(UnknownType.Instance);
                    hoisted.Add(new HoistedTest(pattern is ComparisonPattern constant
                        ? $"({BooleanPatternConditions.OfItsOwnType(constant, $"{held}.Payload", bound => Render(bound, diagnostics))})"
                        : RenderPatternCondition(pattern, $"{held}.Payload", diagnostics), ReadsSlot(pattern)));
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

            case ConjunctionPattern conjunction when ClosedCarriers.Holds(matchedSubject):
                return $"({string.Join(" && ", conjunction.Operands.Select(operand => RenderUnionCondition(operand, union, value, diagnostics, diagnosticSite)))})";

            case TypeTestPattern payload when ResultPatterns.IsPayloadUnion(payload):
                return RenderPayloadUnion(payload, union, value);

            default:
                var scratch = new CSharpWriter();
                var hoisted = new List<HoistedTest>();
                if(!HasTupleSlotAlternatives(pattern) && PatternConstituent(pattern) is { } constituent)
                {
                    value += $".{TestedEntry(constituent, union)}";
                    using var subject = EntrySubject(constituent, union);
                    EmitPattern(pattern, 0, hoisted, scratch, diagnostics, matchCarrier: false);
                }
                else
                {
                    EmitUnionArmPattern(pattern, union, hoisted, scratch, diagnostics, diagnosticSite);
                }

                EmitHoistedTests(hoisted, " && ", scratch, diagnostics);
                return $"({value} is {scratch})";
        }
    }

    private static void EmitUnionConjunction(
        ConjunctionPattern conjunction, UnionType union, List<HoistedTest>? hoisted, CSharpWriter writer,
        DiagnosticBag diagnostics, SyntaxNode? diagnosticSite)
    {
        var opened = false;
        IMistType? constituentSubject = null;
        var operands = Conjuncts(conjunction).ToList();
        var first = operands.FindIndex(operand => PatternConstituent(operand) is not null);
        if(hoisted is not null && first >= 0 && !BooleanPatternConditions.ContainsUnselectedVoid(conjunction)
            && operands.GetRange(first, operands.Count - first) is var held
            && (StructBesideSlot(held) is (0, _) || ReadsThroughView(new ConjunctionPattern(conjunction.Node, conjunction.NarrowedType, held), union)))
        {
            operands.RemoveRange(first, held.Count);
            operands.Add(new ConjunctionPattern(conjunction.Node, conjunction.NarrowedType, held));
        }

        EmitList.Separated(operands, " and ", writer, operand =>
        {
            if(!opened && PatternConstituent(operand is ConjunctionPattern { Operands: [var lead, ..] } ? lead : operand) is { } constituent)
            {
                OpenUnionPattern(constituent, union, writer);
                opened = true;
                constituentSubject = constituent;
            }

            if(!opened)
            {
                EmitUnionArmPattern(operand, union, hoisted, writer, diagnostics, diagnosticSite);
            }
            else if(hoisted is not null && BooleanPatternConditions.ContainsUnselectedVoid(operand))
            {
                // C# rejects a Void pattern on a statically narrowed value, even inside a negation.
                var value = TemporaryName();
                writer.Append($"var {value}");
                hoisted.Add(new HoistedTest(BooleanPatternConditions.Render(operand, value, constituentSubject,
                    (pattern, subject) => BooleanPatternConditions.IsUnselectedVoid(pattern) ? $"((object){subject} is null or {TypeNames.Of("Standard.Void")})"
                        : RenderPatternCondition(pattern, subject, diagnostics),
                    expression => Render(expression, diagnostics),
                    typeTest => TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics)), ReadsSlot(operand)));
            }
            else if(operand is CatchAllPattern { Binding: { } bound } && TypeNameEmitter.IsReferenceKind(bound.Type))
            {
                writer.Append($"{TypeNameEmitter.EmitAsPatternType(bound.Type)} {LocalNames.Designation(bound)}");
            }
            else
            {
                using var subject = EntrySubject(constituentSubject!, union);
                EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics, matchCarrier: false);
            }
        });

        if(opened)
        {
            writer.Append(" }");
        }
    }

    private static void OpenUnionPattern(IMistType constituent, UnionType union, CSharpWriter writer)
    {
        writer.Append($"{{ {TestedEntry(constituent, union)}: ");
    }

    internal static string TestedEntry(IMistType constituent, UnionType union)
    {
        if(UnionStorage.AsksObject(union, constituent))
        {
            return "Payload";
        }

        var closed = TypeNameEmitter.Closed(constituent);
        var present = TypeNameEmitter.PresentOnly(constituent);
        return UnionCarrierNames.TestAccessor(
            present is not null && union.Constituents.Any(entry => ConversionRelation.IsIdentity(entry, present)) ? present : closed, union);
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

    /// <summary>
    /// A Result payload naming a union or optional payload whole tests each of its constituents' tags on
    /// Value's carrier, then rebuilds the payload's own representation for the binding: a carrier converts
    /// from each constituent, an optional's absence is its default.
    /// </summary>
    private static string RenderPayloadUnion(TypeTestPattern test, UnionType union, string value)
    {
        var payload = (UnionType)test.Constituent!;
        var condition = $"({string.Join(" || ", payload.Constituents.Select(part => $"{value}.{UnionCarrierNames.TagTest(part, union)}"))})";
        if(test.Binding is not { } binding)
        {
            return condition;
        }

        var target = TypeNameEmitter.Emit(payload);
        string entry(IMistType part)
        {
            return OptionalUnion.IsVoid(part)
                ? OptionalUnion.IsOptional(payload) ? $"default({target})" : $"({target}){TypeNames.Of("Standard.Void")}.Instance"
                : $"({target}){value}.As{UnionCarrierNames.ConstituentName(part, union)}";
        }

        var parts = payload.Constituents.ToList();
        var converted = entry(parts[^1]);
        for(var i = parts.Count - 2; i >= 0; i--)
        {
            converted = $"{value}.{UnionCarrierNames.TagTest(parts[i], union)} ? {entry(parts[i])} : {converted}";
        }

        return $"({condition} && ({converted}) is var {LocalNames.Designation(binding)})";
    }

    private static bool ContainsPayloadUnion(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => ResultPatterns.IsPayloadUnion(test),
            NegatedPattern negated => ContainsPayloadUnion(negated.Operand),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ContainsPayloadUnion),
            ConjunctionPattern conjunction => conjunction.Operands.Any(ContainsPayloadUnion),
            _ => false,
        };
    }

    internal static IMistType? PatternConstituent(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern typeTest => typeTest is { Constituent: not null, UnionInput: { } union } && UnionStorage.AsksObject(union, typeTest.NarrowedType)
                ? typeTest.NarrowedType : typeTest.Constituent,
            PropertyPattern property => property.TypeTest is { } heading ? PatternConstituent(heading) : null,
            TuplePattern tuple => tuple.Constituent,
            ComparisonPattern comparison when FlagPatterns.Type(comparison.Bound.Type) is { } flags
                && UnknownUnions.Carrier(TypeNameEmitter.Closed(comparison.NarrowedType)) is { } union
                => union.Constituents.FirstOrDefault(part => ReferenceEquals(FlagPatterns.Type(part), flags)),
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