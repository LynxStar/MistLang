using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A struct closing whose slot is stored relative to an anchor is a C# type per refinement, so a value held at one
/// refinement's C# type and tested against, or entering a place of, another is copied and re-encoded. A test whose
/// value is held as a closing of the same struct checks a literal slot with a property pattern that keeps the value's
/// own C# type, so a pattern conjoined after it still reads the struct; a value held in a box or a union is tested
/// against the interface every refinement of the struct implements, and what is conjoined after that test reads the
/// re-encoded value. The binding, and any slot compared at run time, is the value re-encoded to the tested closing's C#
/// type. A test where the value is already spelled as the tested closing is left as it was.
/// </summary>
internal static partial class BodyEmitter
{
    private static ConstructedType? Viewing(IMistType tested, IMistType? subject)
    {
        return Unaliased(TypeNameEmitter.Closed(tested)) is ConstructedType { Definition: MemberType definition } closing
            && SlotAnchors.Viewed(definition)
            && UnionSpecialization.NameOf(closing) is null
            && (subject is null || TypeNameEmitter.Emit(subject) != TypeNameEmitter.Emit(closing))
                ? closing
                : null;
    }

    private static bool Held(IMistType? subject, ConstructedType closing)
    {
        var held = subject is null ? null : Unaliased(TypeNameEmitter.Closed(subject));

        if(held is UnionType union && OptionalUnion.InnerType(union) is { } inner)
        {
            held = Unaliased(TypeNameEmitter.Closed(inner));
        }

        return held is ConstructedType { Definition: var definition } && ReferenceEquals(definition, closing.Definition);
    }

    private static string View(ConstructedType closing, IMistType? subject)
    {
        var members = ErasedShape.Members(closing);

        if(Held(subject, closing))
        {
            return members.Count == 0 ? "{ }" : ErasedShape.Clause(members);
        }

        var view = TypeNameEmitter.EmitView(closing);
        return members.Count == 0 ? view : $"{view} {ErasedShape.Clause(members)}";
    }

    private static string Reencoding(string viewed, ConstructedType closing)
    {
        return $"{viewed}.{SlotAnchors.Reencode}<{string.Join(", ", SlotAnchors.Carriers(closing))}>()";
    }

    private static void EmitViewed(TypeTestPattern typeTest, ConstructedType closing, string bound, List<HoistedTest> hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var viewed = TemporaryName();
        writer.Append($"{View(closing, patternSubject)} {viewed}");
        hoisted.Add(new HoistedTest($"({Reencoding(viewed, closing)} is var {bound})"));

        if(Compared(typeTest.NarrowedType))
        {
            hoisted.AddRange(RuntimeComparisons(typeTest.NarrowedType, bound, diagnostics).Select(test => new HoistedTest(test)));
        }
    }

    private static bool EmitViewedTest(TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest.Refinement is not null || Viewing(typeTest.NarrowedType, patternSubject) is not { } closing)
        {
            return false;
        }

        if(typeTest.Binding is null && !Compared(typeTest.NarrowedType))
        {
            writer.Append(View(closing, patternSubject));
            return true;
        }

        if(hoisted is null)
        {
            writer.Append(View(closing, patternSubject));
            EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(typeTest.NarrowedType), typeTest.Node);
            return true;
        }

        EmitViewed(typeTest, closing, typeTest.Binding is { } binding ? LocalNames.Of(binding) : TemporaryName(), hoisted, writer, diagnostics);
        return true;
    }

    private static bool EmitViewedConjunction(ConjunctionPattern conjunction, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var at = -1;
        ConstructedType? closing = null;

        for(var i = 0; hoisted is not null && i < conjunction.Operands.Count - 1 && at < 0; i++)
        {
            if(conjunction.Operands[i] is TypeTestPattern { Refinement: null } test && Viewing(test.NarrowedType, patternSubject) is { } viewed && !Held(patternSubject, viewed))
            {
                (at, closing) = (i, viewed);
            }
        }

        if(at < 0)
        {
            return false;
        }

        var tested = (TypeTestPattern)conjunction.Operands[at];
        var bound = tested.Binding is { } binding ? LocalNames.Of(binding) : TemporaryName();

        for(var i = 0; i < at; i++)
        {
            EmitPattern(conjunction.Operands[i], ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        EmitViewed(tested, closing!, bound, hoisted!, writer, diagnostics);

        var rest = new CSharpWriter();
        var nested = new List<HoistedTest>();

        using(Subject(tested.NarrowedType))
        {
            EmitList.Separated(conjunction.Operands.Skip(at + 1).ToList(), " and ", rest, operand =>
                EmitPattern(operand, ConjunctionPrecedence, nested, rest, diagnostics));
        }

        hoisted!.Add(new HoistedTest($"({bound} is {rest})"));
        hoisted.AddRange(nested);
        return true;
    }

    private static bool EmitViewedProperty(PropertyPattern property, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(property.TypeTest is not { Refinement: null, TestsAbsence: false } typeTest || Viewing(typeTest.NarrowedType, patternSubject) is not { } closing)
        {
            return false;
        }

        var compared = Compared(typeTest.NarrowedType);
        var binding = property.Binding ?? typeTest.Binding;

        if(binding is null && !compared && property.Subpatterns.Count == 0)
        {
            writer.Append(View(closing, patternSubject));
            return true;
        }

        if(hoisted is null)
        {
            writer.Append(View(closing, patternSubject));
            EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(typeTest.NarrowedType), property.Node);
            return true;
        }

        var viewed = TemporaryName();
        var bound = binding is not null ? LocalNames.Of(binding) : compared ? TemporaryName() : null;
        var inner = new CSharpWriter();
        var nested = new List<HoistedTest>();
        writer.Append($"{View(closing, patternSubject)} {viewed}");

        inner.Append("{ ");
        EmitList.Separated(property.Subpatterns, ", ", inner, subpattern =>
        {
            using var member = Subject(subpattern.MemberType);
            inner.Append($"{IdentifierSpelling.Of(subpattern.MemberName)}: ");
            EmitPattern(subpattern.Pattern, 0, nested, inner, diagnostics);
        });
        inner.Append(bound is null ? " }" : $" }} {bound}");

        hoisted.Add(new HoistedTest($"({Reencoding(viewed, closing)} is {inner})"));
        hoisted.AddRange(nested);

        if(compared)
        {
            hoisted.AddRange(RuntimeComparisons(typeTest.NarrowedType, bound!, diagnostics).Select(test => new HoistedTest(test)));
        }

        return true;
    }

    private static string? ViewedAs(IMistType target, IMistType operand, string bound)
    {
        if(Viewing(target, operand) is not { } closing)
        {
            return null;
        }

        var viewed = TemporaryName();
        return $"{View(closing, operand)} {viewed} && {Reencoding(viewed, closing)} is var {bound}";
    }

    private static bool EmitReencoded(Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var entered = slot is not null && Unaliased(TypeNameEmitter.Closed(slot)) is UnionType union
            ? UnionEntry.Entered(TypeNameEmitter.Closed(value.Type), union)
            : slot;

        if(SlotAnchors.Reencoding(value.Type, entered) is not { } anchors)
        {
            return false;
        }

        var factory = ReferenceEquals(entered, slot) ? null : UnionEntry.Factory(entered!, slot);
        writer.Append(factory is null ? "" : $"{factory}(");
        EmitSubExpression(value, PostfixPrecedence, writer, diagnostics);
        writer.Append($".{SlotAnchors.Reencode}<{string.Join(", ", anchors)}>()");
        writer.Append(factory is null ? "" : ")");
        return true;
    }
}