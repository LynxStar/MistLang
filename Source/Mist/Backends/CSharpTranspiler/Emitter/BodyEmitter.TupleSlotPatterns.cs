using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static TypeTestPattern? PatternTypeTest(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern typeTest => typeTest,
            PropertyPattern property => property.TypeTest,
            _ => null,
        };
    }

    private static bool EmitTupleSlotTest(
        TypeTestPattern typeTest, PropertyPattern? property, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest is not { TupleSlotConstituents: [var constituent], NarrowedType: ITupleType tuple })
        {
            return false;
        }

        var held = TemporaryName();
        var tests = new List<HoistedTest>();
        var binding = property?.Binding ?? typeTest.Binding;
        var subpatterns = property?.Subpatterns ?? [];
        var needsValue = binding is not null || subpatterns.Count > 0;
        var rebound = TestTupleElements(tuple, constituent, held, typeTest.Node, needsValue, tests, diagnostics);
        var value = needsValue ? TupleBindingValue(tuple, constituent, held, rebound) : held;

        writer.Append("{ }");
        if(tests.Count == 0 && value == held && subpatterns.Count == 0)
        {
            if(binding is not null)
            {
                writer.Append($" {LocalNames.Of(binding)}");
            }

            return true;
        }

        writer.Append($" {held}");
        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "tuple slot comparison", TypeDisplay.Mist(tuple), typeTest.Node);
            return true;
        }

        hoisted.AddRange(tests);
        if(subpatterns.Count > 0)
        {
            EmitTuplePropertyTest(value, property, binding, hoisted, diagnostics);
        }
        else if(binding is not null)
        {
            hoisted.Add(new HoistedTest($"({value} is var {LocalNames.Of(binding)})", Binds: true));
        }

        return true;
    }

    private static void EmitTupleSlotAlternatives(
        TypeTestPattern typeTest, PropertyPattern? property, UnionType union,
        List<HoistedTest> hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var tuple = (ITupleType)typeTest.NarrowedType;
        var carrier = TemporaryName();
        var binding = property?.Binding ?? typeTest.Binding;
        var subpatterns = property?.Subpatterns ?? [];
        var needsValue = binding is not null || subpatterns.Count > 0;
        var result = new CSharpWriter();
        var answer = needsValue ? $"{TypeNames.Of("System.Nullable")}<{TypeNameEmitter.Emit(tuple)}>" : "bool";
        writer.Append($"var {carrier}");

        // Each arm tests the active tuple in its erased representation before the result supplies one binding in the tested type.
        result.Append($"({carrier} switch {{ ");
        var alternatives = typeTest.TupleSlotConstituents
            .Select(constituent => (Constituent: constituent, Accessor: UnionCarrierNames.TestAccessor(TypeNameEmitter.Closed(constituent), union)))
            .DistinctBy(alternative => alternative.Accessor, StringComparer.Ordinal);
        foreach(var (constituent, accessor) in alternatives)
        {
            var held = TemporaryName();
            var tests = new List<HoistedTest>();
            var rebound = TestTupleElements(tuple, constituent, held, typeTest.Node, needsValue, tests, diagnostics);
            var value = needsValue ? $"({answer}){TupleBindingValue(tuple, constituent, held, rebound)}" : "true";
            result.Append($"{{ {accessor}: {{ }} {held} }}");
            EmitHoistedTests(tests, " when ", result, diagnostics);
            result.Append($" => {value}, ");
        }

        result.Append(needsValue ? "_ => null })" : "_ => false })");
        if(needsValue)
        {
            EmitTuplePropertyTest(result.ToString(), property, binding, hoisted, diagnostics);
        }
        else
        {
            hoisted.Add(new HoistedTest(result.ToString()));
        }
    }

    private static string TupleBindingValue(ITupleType tuple, ITupleType constituent, string held, string? rebound)
    {
        var target = TypeNameEmitter.Emit(tuple);
        return rebound is not null || target != TypeNameEmitter.EmitErased(constituent) ? $"({target}){rebound ?? held}" : held;
    }

    private static void EmitTuplePropertyTest(
        string value, PropertyPattern? property, LocalVariable? binding,
        List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        var clause = new CSharpWriter();
        var nested = new List<HoistedTest>();
        var bound = binding is null ? null : LocalNames.Of(binding);
        EmitPropertyClause(property, [], bound, nested, clause, diagnostics);
        hoisted.Add(new HoistedTest($"({value} is {clause})"));
        hoisted.AddRange(nested);
    }

    private static string? TestTupleElements(
        ITupleType tuple, ITupleType constituent, string held, SyntaxNode node, bool binds, List<HoistedTest> tests, DiagnosticBag diagnostics)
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
        return values.Count < 2 ? $"{TypeNames.Of("System.ValueTuple")}.Create({contents})" : $"({contents})";
    }

    private static string? TestTupleElement(
        IMistType element, IMistType source, string read, SyntaxNode node, bool binds, List<HoistedTest> tests, DiagnosticBag diagnostics)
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
}