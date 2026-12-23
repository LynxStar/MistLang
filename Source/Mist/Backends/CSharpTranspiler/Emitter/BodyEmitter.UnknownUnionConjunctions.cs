using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A test for a union over an <c>unknown</c> rebuilds the union's carrier beside the pattern. What follows the test in its
/// conjunction and reads one of the union's constituents, or binds the union, meets that carrier rather than the object. A
/// constant beside the test is compared with the object, which holds the payload itself.
/// </summary>
internal static partial class BodyEmitter
{
    internal static bool NarrowsToUnion(ConjunctionPattern conjunction)
    {
        return Conjuncts(conjunction).SkipWhile(operand => UnknownUnions.Asked(operand) is null).Skip(1).Any(ReadsCarrier);
    }

    private static bool ReadsCarrier(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => ReadsCarrier(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.Any(ReadsCarrier),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ReadsCarrier),
            _ => PatternConstituent(pattern) is not null || PatternUnion(pattern) is not null
                || (pattern.Binding is { } binding && UnknownUnions.Carrier(binding.Type) is not null),
        };
    }

    private static bool EmitUnknownUnionConjunction(ConjunctionPattern conjunction, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || !NarrowsToUnion(conjunction))
        {
            return false;
        }

        var operands = Conjuncts(conjunction).ToList();
        var at = operands.FindIndex(operand => UnknownUnions.Asked(operand) is not null);
        var asked = UnknownUnions.Asked(operands[at])!;
        var union = UnknownUnions.Carrier(asked.NarrowedType)!;
        var rest = operands.Skip(at + 1).ToLookup(ReadsCarrier);

        foreach(var operand in operands.Take(at).Concat(rest[false]))
        {
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        var bound = TemporaryName();
        writer.Append($"var {bound}");
        var binding = asked.Binding is { IsDiscard: false } named ? named : new LocalVariable(TemporaryName(), union);
        hoisted.Add(RenderBooleanPatternGuard(new TypeTestPattern(asked.Node, asked.NarrowedType, binding), bound, hoisted, diagnostics));

        using var subject = Subject(union);
        hoisted.Add(new HoistedTest(RenderPatternCondition(
            rest[true].ToList() is [var only] ? only : new ConjunctionPattern(conjunction.Node, conjunction.NarrowedType, [.. rest[true]]) { UnionInput = union },
            LocalNames.Of(binding), diagnostics)));
        return true;
    }
}