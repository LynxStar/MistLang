using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What <see cref="ReadonlyInference"/> infers for an unmarked member from members it runs without naming them.
/// Formatting and matching patterns run the callbacks selected for each operation.
/// Readonly-contexts Requirement 10.8 judges each of these by its status. Purity Requirement 9.1 says that code
/// the program cannot see keeps no promise, so a formatter the model does not answer counts as a write. The
/// inference is asked without a purity oracle, as the emitter asks it.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyInferenceImplicitCallTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType boolean;
    private readonly ClassType text;
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly Field total;

    public ReadonlyInferenceImplicitCallTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
        text = model.Type("String");
        text.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        var ledger = HandBuiltModel.Class("Ledger");
        total = new Field("Total", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = ledger };
        ledger.FieldsList.Add(total);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void FormattingAFormattableValueWhoseToStringTheModelDoesNotAnswerIsAWrite(bool answersReadonlyToString, bool expected)
    {
        var opaque = HandBuiltModel.Class("Opaque");
        var (contract, slot) = FormattingFragments.Formattable(text);
        opaque.BaseAbstractTypes.Add(contract);

        if(answersReadonlyToString)
        {
            opaque.MethodsList.Add(new Method("ToString", text, slot.ParametersList, slot.Modifiers with { IsReadonly = true })
            {
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "opaque"), text)),
                DeclaringType = opaque,
            });
        }

        var shown = new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(Handed("value", opaque))], text);

        Assert.Equal(expected, new ReadonlyInference().IsReadonly(Member(new ReturnStatement(shown, text))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormattingAClassFollowsItsObjectSlotFill(bool writes)
    {
        var slots = new NativeSlotFragments();
        var native = new ClassType("Object", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        native.MethodsList.Add(new Method("ToString", text, [], DeclarationFragments.Public)
        {
            DeclaringType = native,
            SlotKind = NativeSlotKind.Defaulted,
            IsNativeNewSlot = true,
        });
        var formatted = slots.Source("Formatted", native);
        formatted.MethodsList.Add(new Method("ToString", text, [], DeclarationFragments.Public)
        {
            DeclaringType = formatted,
            DeclarationNode = HandBuiltModel.Node(),
            Body = Returning(writes, HandBuiltModel.Literal(text, "formatted")),
        });
        var shown = new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(Handed("value", formatted))], text);

        Assert.Equal(!writes, new ReadonlyInference().IsReadonly(Member(new ReturnStatement(shown, text))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyGetterOnlyAffectsInferenceWhenItsValueIsUsed(bool binds)
    {
        var node = HandBuiltModel.Node();
        var property = new Property("P", integer, default) { Getter = new PropertyAccessor { Body = Returning(writes: true) } };
        var inner = new CatchAllPattern(node, integer, binds ? new LocalVariable("item", integer) : null);
        var entry = new PropertySubpattern(node, property.Name, inner, integer, new PropertyResult(property, integer, []));
        var pattern = new PropertyPattern(node, probe, [entry]);
        var matched = new IsPatternExpression(node, Handed("s", probe), pattern, boolean);

        Assert.Equal(!binds, new ReadonlyInference().IsReadonly(Member(new ReturnStatement(matched, boolean))));
    }

    [Theory]
    [InlineData("count-writing-a-static", false)]
    [InlineData("element-getter-writing-a-static", false)]
    [InlineData("bodiless-element-getter", false)]
    [InlineData("range-getter-writing-a-static", false)]
    [InlineData("all-writing-nothing", true)]
    public void AListPatternsReadsAreJudgedByTheCountElementAndRangeGettersTheyCall(string getters, bool expected)
    {
        var strip = HandBuiltModel.Class("Strip");
        var count = new Property("Count", integer, default)
        {
            Getter = new PropertyAccessor { Body = Returning(writes: getters == "count-writing-a-static") },
            DeclaringType = strip,
        };
        strip.PropertiesList.Add(count);
        var element = new Indexer(integer, [new Parameter("index", integer)], default)
        {
            Getter = getters == "bodiless-element-getter"
                ? new PropertyAccessor()
                : new PropertyAccessor { Body = Returning(writes: getters == "element-getter-writing-a-static") },
            DeclaringType = strip,
        };
        strip.IndexersList.Add(element);
        var range = new Indexer(strip, [new Parameter("range", model.Type("Range"))], default)
        {
            Getter = new PropertyAccessor { Body = Returning(writes: getters == "range-getter-writing-a-static") },
            DeclaringType = strip,
        };
        strip.IndexersList.Add(range);
        var first = new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), integer, new LocalVariable("first", integer)), IsSlice: false, integer);
        var rest = new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), strip, new LocalVariable("rest", strip)), IsSlice: true, strip);
        var pattern = new ListPattern(HandBuiltModel.Node(), [first, rest], strip)
        {
            Reads = new CountedIndexer(element, integer, count),
            Slice = new CountedSlice(count, range, null),
        };
        var matched = new IsPatternExpression(HandBuiltModel.Node(), Handed("s", strip), pattern, boolean);

        Assert.Equal(expected, new ReadonlyInference().IsReadonly(Member(new LocalDeclarationStatement(new LocalVariable("matches", boolean), matched))));
    }

    private Method Member(Statement statement)
    {
        return new Method("Look", integer, [], default) { Body = HandBuiltModel.Block(statement), DeclaringType = probe };
    }

    private Block Returning(bool writes, Expression? value = null)
    {
        var one = HandBuiltModel.Literal(integer, 1L);
        value ??= one;
        return writes
            ? HandBuiltModel.Block(
                new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), total), one, integer)),
                new ReturnStatement(value, value.Type))
            : HandBuiltModel.Block(new ReturnStatement(value, value.Type));
    }

    private static LocalReferenceExpression Handed(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }
}