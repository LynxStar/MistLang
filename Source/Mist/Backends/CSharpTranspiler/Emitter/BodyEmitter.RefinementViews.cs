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
/// type. A test where the value is already spelled as the tested closing is left as it was. A union carrier holds a
/// closing at its whole-domain carrier, and a box or a union carrier holds a tuple or function type holding one with that
/// closing at its whole-domain carrier, so a value is re-encoded to that spelling where it is erased, and a test there
/// names that spelling and re-encodes what it binds.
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
            if(conjunction.Operands[i] is TypeTestPattern { Refinement: null } test && !TestsAncestor(test) && Viewing(test.NarrowedType, patternSubject) is { } viewed && !Held(patternSubject, viewed))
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

        var erasing = Erases(slot) && (Unaliased(TypeNameEmitter.Closed(slot!)) is UnknownType ? !TypeNameEmitter.IsWholeCase(value.Type) : entered is not null);

        if(erasing)
        {
            if(!TypeNameEmitter.ErasesDifferently(value.Type))
            {
                return false;
            }

            var rendered = $"({Render(value, diagnostics)})";
            var erased = Erased(rendered, value.Type) ?? rendered;
            var through = ReferenceEquals(entered, slot) ? null : UnionEntry.Factory(entered!, slot);
            writer.Append(through is null ? erased : $"{through}({erased})");
            return true;
        }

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

    private static bool Erases(IMistType? held)
    {
        return held is not null && Unaliased(TypeNameEmitter.Closed(held)) switch
        {
            UnknownType => true,
            UnionType union => !OptionalUnion.IsOptional(union),
            _ => false,
        };
    }

    private static string? Erased(string value, IMistType type)
    {
        return Reencoded(value, type, erasing: true);
    }

    private static string? Reencoded(string value, IMistType type, bool erasing)
    {
        if(!TypeNameEmitter.ErasesDifferently(type))
        {
            return null;
        }

        switch(Unaliased(TypeNameEmitter.Closed(type)))
        {
            case RefinedType refined:
                return Reencoded(value, refined.BaseType, erasing);

            case ConstructedType closing when TypeNameEmitter.IsWholeCase(closing):
                var carriers = erasing ? SlotAnchors.Own((MemberType)closing.Definition).Select(SlotAnchors.Canonical) : SlotAnchors.Carriers(closing);
                return $"{value}.{SlotAnchors.Reencode}<{string.Join(", ", carriers)}>()";

            case ITupleType tuple:
                var elements = TypeNameEmitter.Expand(tuple.ElementTypes);
                var held = TemporaryName();
                var parts = elements.Select((element, i) => Reencoded($"{held}.{ValueTupleNesting.Path(i)}", element, erasing) ?? $"{held}.{ValueTupleNesting.Path(i)}");
                var built = elements.Count < 2 ? $"System.ValueTuple.Create({string.Join(", ", parts)})" : $"({string.Join(", ", parts)})";
                return $"({value} is var {held} ? {built} : default)";

            case FunctionType function:
                var parameters = TypeNameEmitter.Expand(function.ParameterTypes);
                var invoked = TemporaryName();
                var names = parameters.Select(_ => TemporaryName()).ToList();
                var call = $"{invoked}({string.Join(", ", parameters.Select((parameter, i) => Reencoded(names[i], parameter, !erasing) ?? names[i]))})";
                var body = OptionalUnion.IsVoid(function.ReturnType) ? call : Reencoded(call, function.ReturnType, erasing) ?? call;
                var target = erasing ? TypeNameEmitter.EmitErased(function) : TypeNameEmitter.Emit(function);
                return $"({value} is var {invoked} ? ({target})(({string.Join(", ", names)}) => {body}) : default)";

            default:
                return EmissionDiagnostics.Fallback("erased closing", TypeDisplay.Mist(type), value);
        }
    }

    private static bool EmitTupleSlotTest(TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest is not { TestsTupleSlots: true, Constituent: ITupleType constituent, NarrowedType: ITupleType tuple })
        {
            return false;
        }

        writer.Append("{ }");
        var held = TemporaryName();
        var tests = new List<HoistedTest>();
        var bound = typeTest.Binding is { } binding ? LocalNames.Of(binding) : null;
        var rebound = TestTupleElements(tuple, constituent, held, typeTest.Node, bound is not null, tests, diagnostics);
        if(bound is not null)
        {
            var target = TypeNameEmitter.Emit(tuple);
            var bindingValue = rebound ?? held;
            if(rebound is not null || target != TypeNameEmitter.EmitErased(constituent))
            {
                bindingValue = $"({target}){bindingValue}";
            }

            if(bindingValue != held || tests.Count > 0)
            {
                tests.Add(new HoistedTest($"({bindingValue} is var {bound})"));
            }
        }

        if(tests.Count > 0)
        {
            writer.Append($" {held}");
            if(hoisted is null)
            {
                EmissionDiagnostics.Report(diagnostics, "tuple slot comparison", TypeDisplay.Mist(tuple), typeTest.Node);
            }
            else
            {
                hoisted.AddRange(tests);
            }
        }
        else if(bound is not null)
        {
            writer.Append($" {bound}");
        }

        return true;
    }

    private static string? TestTupleElements(
        ITupleType tuple, ITupleType constituent, string held, Storm.Runtime.SyntaxNode node, bool binds, List<HoistedTest> tests, DiagnosticBag diagnostics)
    {
        var values = new List<string>();
        var rebuilt = false;
        var elements = TypeNameEmitter.Expand(tuple.ElementTypes).Zip(TypeNameEmitter.Expand(constituent.ElementTypes));

        foreach(var ((element, source), i) in elements.Select((pair, i) => (pair, i)))
        {
            var read = $"{held}.{ValueTupleNesting.Path(i)}";
            var adjusted = element is ITupleType nested && source is ITupleType storage
                ? TestTupleElements(nested, storage, read, node, binds, tests, diagnostics)
                : TestTupleElement(element, source, read, node, binds, tests, diagnostics);
            values.Add(adjusted ?? read);
            rebuilt |= adjusted is not null;
        }

        if(!binds || !rebuilt)
        {
            return null;
        }

        var contents = string.Join(", ", values);
        return values.Count < 2 ? $"System.ValueTuple.Create({contents})" : $"({contents})";
    }

    private static string? TestTupleElement(
        IMistType element, IMistType source, string read, Storm.Runtime.SyntaxNode node, bool binds, List<HoistedTest> tests, DiagnosticBag diagnostics)
    {
        var spelled = TypeNameEmitter.EmitErased(element);
        var storage = TypeNameEmitter.EmitErased(source);
        string? matched = null;
        if(spelled != "dynamic" && spelled != storage)
        {
            matched = TemporaryName();
            tests.Add(new HoistedTest($"((object){read} is {spelled} {matched})"));
        }

        ReportUnstatedElements(element, node, diagnostics);
        var value = matched ?? read;
        var members = ErasedShape.Members(element);
        if(members.Count > 0)
        {
            tests.Add(new HoistedTest($"{value} is {ErasedShape.Clause(members)}"));
        }

        var comparisons = RuntimeComparisons(element, value, diagnostics);
        if(members.Count == 0 && matched is null && !TypeNameEmitter.IsValueKind(element)
            && (comparisons.Count > 0 || spelled != storage))
        {
            tests.Add(new HoistedTest($"{read} is not null"));
        }

        tests.AddRange(comparisons.Select(comparison => new HoistedTest(comparison)));
        return binds ? Reencoded(value, element, erasing: false) ?? matched : null;
    }

    private static bool EmitErasedTest(TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest.Refinement is not null || !Erases(patternSubject) || TypeNameEmitter.IsWholeCase(typeTest.NarrowedType)
            || !TypeNameEmitter.ErasesDifferently(typeTest.NarrowedType))
        {
            return false;
        }

        using(TypeNameEmitter.Erasing())
        {
            writer.Append(TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics));
        }

        var compared = Compared(typeTest.NarrowedType);

        if(typeTest.Binding is null && !compared)
        {
            return true;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(typeTest.NarrowedType), typeTest.Node);
            return true;
        }

        var held = TemporaryName();
        var bound = typeTest.Binding is { } binding ? LocalNames.Of(binding) : TemporaryName();
        writer.Append($" {held}");
        hoisted.Add(new HoistedTest($"({Reencoded(held, typeTest.NarrowedType, erasing: false)} is var {bound})"));

        if(compared)
        {
            hoisted.AddRange(RuntimeComparisons(typeTest.NarrowedType, bound, diagnostics).Select(test => new HoistedTest(test)));
        }

        return true;
    }
}