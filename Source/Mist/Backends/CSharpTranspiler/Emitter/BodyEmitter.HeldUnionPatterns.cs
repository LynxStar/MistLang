using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool AsksHeldUnion(Pattern pattern)
    {
        if(pattern is not (NegatedPattern or DisjunctionPattern) || matchedSubject is not { } held)
        {
            return false;
        }

        // Beside a test already made of the held object, the pattern meets that object and not the carrier its type names.
        return UnknownUnions.HoldsUnknown(held)
            ? HeldUnions.IsTested(pattern.NarrowedType)
            : HeldUnions.Decides(pattern, held) && BooleanPatternConditions.Requires(pattern, held, patternSubject);
    }

    private static bool EmitHeldUnionTest(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || pattern is NegatedPattern or DisjunctionPattern || !HeldUnions.Tests(pattern, matchedSubject))
        {
            return false;
        }

        var operands = Conjuncts(pattern).ToList();
        var first = operands.FindIndex(operand => HeldUnions.IsTest(operand, matchedSubject));
        if(first < 0)
        {
            return false;
        }

        foreach(var operand in operands.Take(first))
        {
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        var bound = TemporaryName();
        writer.Append($"var {bound}");
        var held = HeldUnions.Held(operands[first], matchedSubject, bound);
        var tested = first == operands.Count - 1 ? operands[first]
            : new ConjunctionPattern(pattern.Node, pattern.NarrowedType, operands[first..]);
        using var subject = Subject(UnknownType.Instance);
        hoisted.Add(new HoistedTest(RenderPatternCondition(tested, held, diagnostics)));
        return true;
    }

    private static bool EmitEnteredUnion(Pattern test, List<HoistedTest>? hoisted, CSharpWriter writer, Action<List<HoistedTest>, CSharpWriter> emitTest)
    {
        var asked = HeldUnions.Asked(test);
        var parameter = HeldUnions.Entered(test, matchedSubject);
        if(hoisted is null || asked is null || (parameter is null && !UnknownUnions.AsksAbsent(matchedSubject, asked)))
        {
            return false;
        }

        var value = TemporaryName();
        var entered = new CSharpWriter();
        var tests = new List<HoistedTest>();
        writer.Append($"var {value}");
        var held = UnknownUnions.WithVoid(value, matchedSubject, asked);
        using var subject = Subject(patternSubject, matched: null);
        emitTest(tests, entered);
        hoisted.Add(new HoistedTest($"{(parameter is null ? $"({held})" : $"{SlotReach.Read(parameter)}.Enter({held})")} is {entered}"));
        hoisted.AddRange(tests);
        return true;
    }

    private static string OpenedRead(string read, IMistType type, params IEnumerable<Pattern> patterns)
    {
        return UnknownUnions.ReadingView(type) is var (opening, closing) ? $"{opening}{read}{closing}"
            : patterns.Any(NamesElement) ? $"({UnknownEntries.Read(read, type)})"
            : OpensElements(type, patterns) ? $"(({TypeNameEmitter.Dynamic}){UnknownEntries.Read(read, type)})"
            : read;
    }

    private static bool OpensRead(IMistType type, IEnumerable<Pattern> patterns)
    {
        return UnknownUnions.ReadingView(type) is not null || patterns.Any(NamesElement) || OpensElements(type, patterns);
    }

    private static bool OpensElements(IMistType type, IEnumerable<Pattern> patterns)
    {
        return HeldUnions.IsViewed && UnknownEntries.IsTuple(type) && patterns.All(IsPositional);
    }

    private static bool NamesElement(Pattern pattern)
    {
        return pattern is PropertyPattern property
            ? property is { TypeTest: null, Subpatterns.Count: > 0 } && TypeNameEmitter.TupleSlots(property.NarrowedType) is not null
            : pattern is NegatedPattern or ConjunctionPattern or DisjunctionPattern && Parts(pattern).Any(NamesElement);
    }

    private static bool IsPositional(Pattern pattern)
    {
        return pattern switch
        {
            TuplePattern tuple => tuple is { TestedType: null, Binding: null } && tuple.Elements.Zip(TypeNameEmitter.TupleSlots(tuple.NarrowedType) ?? [])
                .All(each => TypeNameEmitter.TupleSlots(each.Second) is null || IsPositional(each.First)),
            CatchAllPattern => true,
            NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(pattern).All(IsPositional),
            _ => false,
        };
    }
}