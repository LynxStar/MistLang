using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A test of an object against a tuple holding a struct closed with a literal. The box keeps the C# type of the refinement
/// the struct was made with, so no C# type names every tuple that fits: the object is asked for its own tuple type with the
/// struct's slots left open, the tuple is rebuilt at the tested type, and the pattern is matched against that, beside the
/// literal slots it promises.
/// </summary>
internal static partial class BodyEmitter
{
    internal static bool OpensTuple(Pattern pattern, IMistType? subject)
    {
        return Opened(pattern, subject) is not null;
    }

    private static ITupleType? Opened(Pattern pattern, IMistType? subject)
    {
        return pattern switch
        {
            TuplePattern { TestedType: { } tested, Constituent: null, CorrelatedInput: null, OpenPack: null } => Opened(tested, nested: false),
            TypeTestPattern { Constituent: null, Refinement: null, TestsAbsence: false, TupleSlotConstituents.Count: 0 } test when HoldsAnyObject(subject)
                => Opened(test.NarrowedType, nested: true),
            _ => null,
        };
    }

    private static ITupleType? Opened(IMistType tested, bool nested)
    {
        return Unaliased(TypeNameEmitter.Closed(tested)) is ITupleType tuple
            && Structs(tuple).ToList() is { Count: > 0 } structs && structs.TrueForAll(IsLiteral)
            && (!nested || structs.Exists(closing => !TypeNameEmitter.IsWholeCase(closing)))
                ? tuple
                : null;
    }

    private static bool HoldsAnyObject(IMistType? subject)
    {
        return subject is not null && Unaliased(TypeNameEmitter.Closed(OptionalPatternSubject(subject) ?? subject)) is UnknownType;
    }

    private static IEnumerable<ConstructedType> Structs(ITupleType tuple)
    {
        return TypeNameEmitter.Expand(tuple.ElementTypes).Select(element => Unaliased(TypeNameEmitter.Closed(element))).SelectMany(element => element switch
        {
            ITupleType nested => Structs(nested),
            ConstructedType closing when TypeNameEmitter.HasView(closing) => [closing],
            _ => [],
        });
    }

    private static bool IsLiteral(ConstructedType closing)
    {
        return SlotAnchors.Own((MemberType)closing.Definition).All(slot => SlotRoutes.Argument(closing, slot) is LiftedType);
    }

    private static bool EmitOpenedTuple(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null)
        {
            return false;
        }

        var operands = Conjuncts(pattern).ToList();
        var subject = patternSubject ?? matchedSubject;
        var at = operands.FindIndex(operand => OpensTuple(operand, subject));

        if(at < 0)
        {
            return false;
        }

        var tuple = Opened(operands[at], subject)!;
        var held = TemporaryName();
        var rebuilt = TemporaryName();

        foreach(var operand in operands.Take(at))
        {
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        writer.Append($"{{ }} {held}");
        hoisted.Add(new HoistedTest(UnknownClosings.HoldsTuple(tuple, held)));
        hoisted.Add(new HoistedTest($"({RebuiltAt(tuple, held)} is {ErasedShape.Clause(ErasedShape.Members(tuple))} {rebuilt})"));

        using var tested = Subject(tuple);
        hoisted.AddRange(operands.Skip(at).Select(operand => new HoistedTest(RenderPatternCondition(Rebased(operand), rebuilt, diagnostics))));
        return true;
    }

    private static Pattern Rebased(Pattern pattern)
    {
        return pattern is TuplePattern tuple
            ? new TuplePattern(tuple.Node, tuple.Elements, tuple.NarrowedType, testedType: null, tuple.Binding) { IsFailed = tuple.IsFailed, MovesScrutinee = tuple.MovesScrutinee }
            : pattern;
    }

    private static string RebuiltAt(ITupleType tuple, string held)
    {
        var elements = TypeNameEmitter.Expand(tuple.ElementTypes).Select((element, position) =>
        {
            var read = $"(({TypeNames.Of("System.Runtime.CompilerServices.ITuple")})(object){held})[{position}]!";
            return Unaliased(TypeNameEmitter.Closed(element)) switch
            {
                ITupleType nested => RebuiltAt(nested, $"({read})"),
                ConstructedType closing when TypeNameEmitter.HasView(closing) => Unboxed(closing, read, erasing: false),
                _ when Reencoded($"(({TypeNameEmitter.EmitErased(element)}){read})", element, erasing: false) is { } reencoded => reencoded,
                _ => $"({TypeNameEmitter.Emit(element)}){read}",
            };
        }).ToList();
        return elements.Count < 2 ? $"{TypeNames.Of("System.ValueTuple")}.Create({string.Join(", ", elements)})" : $"({string.Join(", ", elements)})";
    }

    private static string RenderOpenedAs(AsExpression asExpression, DiagnosticBag diagnostics)
    {
        var bound = new LocalVariable($"__as{asExpression.Node.Span.Start}", asExpression.TargetType);
        var test = RenderPatternCondition(new TypeTestPattern(asExpression.Node, asExpression.TargetType, bound), Render(asExpression.Operand, diagnostics), diagnostics);
        return $"({test} ? {bound.Name} : default({TypeNameEmitter.EmitOptional(asExpression.TargetType)}))";
    }
}