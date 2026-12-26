using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitTuplePattern(
        TuplePattern tuple, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(tuple.MatchesByElement)
        {
            EmitByElement(tuple, hoisted, writer, diagnostics);
            return;
        }

        if(tuple.TestedType is { } named)
        {
            ReportUnstatedArguments(named, heldSubject, tuple.Node, diagnostics);
        }

        var matched = MatchedElements(tuple, matchedSubject);
        var opened = OpenedTuple(tuple.TestedType, patternSubject ?? matchedSubject);
        using var elements = Subject(null);
        var (widthMissed, tested) = PackTuplePatterns.Lowering(tuple);

        if(!widthMissed && EmitOpenedTuple(opened, tuple.Node, hoisted, writer, diagnostics) is { } rebuilt)
        {
            var (inner, nested) = (new CSharpWriter(), new List<HoistedTest>());
            EmitTupleElements(tuple, tested: null, widthMissed, matched, nested, inner, diagnostics);
            hoisted!.Add(new HoistedTest($"({rebuilt} is {inner})"));
            hoisted.AddRange(nested);
            return;
        }

        EmitTupleElements(tuple, tested, widthMissed, matched, hoisted, writer, diagnostics);
    }

    // C# matches a bare positional pattern over an object through ITuple, which the reference type System.Tuple implements too.
    private static void EmitByElement(TuplePattern tuple, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var elements = Subject(null);
        writer.Append("(");
        EmitTupleElements(tuple, tested: null, widthMissed: false, MatchedElements(tuple, null), hoisted, writer, diagnostics);
        writer.Append($" and {TypeNames.Of("System.ValueType")})");
    }

    private static void EmitTupleElements(
        TuplePattern tuple, IMistType? tested, bool widthMissed, IReadOnlyList<IMistType>? matched,
        List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(widthMissed)
        {
            writer.Append("(object and ");
        }

        if(tested is not null)
        {
            writer.Append(TypeNameEmitter.EmitAsPatternType(tested));
        }

        writer.Append("(");

        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            var element = tuple.Elements[i];

            // At width zero this branch is unreachable; typed bindings avoid ITuple's nullable element contract.
            if(widthMissed && tested is null && element is CatchAllPattern { Binding: { } binding })
            {
                writer.Append($"object {LocalNames.Of(binding)}");
                continue;
            }

            if(hoisted is not null && EnumVariantTested(element) is { } variant)
            {
                var bound = TemporaryName();
                writer.Append($"var {bound}");
                hoisted.Add(new HoistedTest(VariantTest(bound, variant, diagnostics)));
                continue;
            }

            using var held = Subject(null, matched?[i]);
            EmitStoredElementPattern(element, hoisted, writer, diagnostics);
        }

        writer.Append(")");

        if(tuple.Binding is { } whole)
        {
            writer.Append($" {LocalNames.Designation(whole)}");
        }

        if(widthMissed)
        {
            writer.Append(")");
        }
    }

    internal static IReadOnlyList<IMistType>? MatchedElements(TuplePattern tuple, IMistType? subject)
    {
        if(tuple.MatchesByElement)
        {
            return [.. tuple.Elements.Select(_ => UnknownType.Instance)];
        }

        var types = WrittenSlots(tuple.TestedType ?? tuple.Constituent ?? subject) ?? WrittenSlots(tuple.NarrowedType);
        return types?.Count == tuple.Elements.Count ? types : null;
    }

    // An element written as a type parameter stays one, so a copy closed with a union still tests the object that union holds.
    private static IReadOnlyList<IMistType>? WrittenSlots(IMistType? type)
    {
        return type is not null && Unaliased(type) is ITupleType tuple && !tuple.ElementTypes.Any(element => element is SpreadType)
            ? tuple.ElementTypes
            : TypeNameEmitter.TupleSlots(type);
    }
}