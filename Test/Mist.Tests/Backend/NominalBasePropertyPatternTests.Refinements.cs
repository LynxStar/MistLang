using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class NominalBasePropertyPatternTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [Trait("Tier", "2")]
    public void BooleanPropertyTestsUseTheLiteralCarrierTestedInTheConjunction(bool isStruct, bool switched, bool optional)
    {
        var definition = isStruct ? root : Generic(HandBuiltModel.Class("Root<>"));
        var nominal = slots.Closed(definition, UnknownType.Instance);
        var literal = slots.Closed(definition, slots.Literal(4));
        IMistType held = optional ? new UnionType([nominal, slots.Refinements.Built.Type("Void")]) : nominal;
        var word = new Field("Word", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = definition };
        var regex = new RegexPattern(HandBuiltModel.Node(), word.Type, "word");
        var member = new PropertySubpattern(HandBuiltModel.Node(), word.Name, regex, word.Type, new FieldResult(word, definition, []));
        var property = new PropertyPattern(HandBuiltModel.Node(), literal, [member]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), literal, null);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), literal, [test, property]);
        var pattern = new NegatedPattern(HandBuiltModel.Node(), held, both);
        var scrutinee = HandBuiltRefinements.Local(held);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), held, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), pattern, null, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, slots.Refinements.Bool);

        var present = new ExpressionStatement(HandBuiltRefinements.Local(nominal, "present"));
        using var bases = SlotBases.Enter(ModelWithTest(held, pattern, present).Model);
        var emitted = PropertyPatternEmissionTests.Emit(expression);
        var receiver = isStruct && (switched || !optional) ? "__e2" : "__e1";
        var typedReceiver = $"((Probe.Root<Const_4>)(object){receiver})";

        if(optional)
        {
            Assert.Contains($"({receiver} is Probe.Root<Const_4>) && ({typedReceiver} is {{ Word: var", emitted);
        }
        else
        {
            Assert.Contains($"({receiver} is Probe.Root<Const_4>) && ({typedReceiver} is var __e3 && (__e3 is {{ Word: var", emitted);
            Assert.Contains($"(System.Runtime.CompilerServices.Unsafe.Unbox<Probe.Root<Const_4>>((object){receiver}) = __e3) is var _ && __e5", emitted);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Tier", "2")]
    public void ListMemberTestsReadOneCopyOfTheElementAndPreserveAbsence(bool optional, bool negated)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        IMistType element = optional ? new UnionType([closing, slots.Refinements.Built.Type("Void")]) : closing;
        var array = SizedSequenceTypes.ArrayOf(element, length: null);
        var next = new Property("Next", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(next);
        var property = new PropertyPattern(HandBuiltModel.Node(), closing, [Read(next.Name, new PropertyResult(next, root, [])), ReadId()]);
        Pattern nested = negated ? new NegatedPattern(HandBuiltModel.Node(), element, property) : property;
        var list = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(nested, IsSlice: false, element)], array);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(array), list, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(array, list).Model);

        Assert.Equal(negated
            ? "value is [(null or { ǀCopy: not { ǀProp_Next: 0, ǀRef_Id: 0 } })]"
            : "value is [{ ǀCopy: { ǀProp_Next: 0, ǀRef_Id: 0 } }]", PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [Trait("Tier", "2")]
    public void TupleMemberTestsReadOneCopyOfTheOptionalElementAndPreserveAbsence(bool nested, bool negated)
    {
        var node = HandBuiltModel.Node();
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var property = new PropertyPattern(node, closing, [ReadId()]);
        var first = negated ? (Pattern)new NegatedPattern(node, optional, property) : property;
        var zero = new ComparisonPattern(node, slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        var pair = new TupleType([optional, slots.Int]);
        var pattern = new TuplePattern(node, [first, zero], pair, testedType: null, binding: null);
        if(nested)
        {
            var outer = new TupleType([pair, slots.Int]);
            pattern = new TuplePattern(node, [pattern, zero], outer, testedType: null, binding: null);
        }

        var expression = new IsPatternExpression(node, HandBuiltRefinements.Local(pattern.NarrowedType), pattern, slots.Refinements.Bool);
        using var bases = SlotBases.Enter(ModelWithTest(pattern.NarrowedType, pattern).Model);
        var element = negated ? "(null or { ǀCopy: not { ǀRef_Id: 0 } })" : "{ ǀCopy: { ǀRef_Id: 0 } }";
        var positional = $"({element}, 0)";

        Assert.Equal(nested ? $"value is ({positional}, 0)" : $"value is {positional}", PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APositionalTuplePatternUsesTheStorageOfItsSelectedUnionConstituent()
    {
        var node = HandBuiltModel.Node();
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var pair = new TupleType([optional, slots.Int]);
        var union = new UnionType([pair, new TupleType([slots.Int, slots.Int, slots.Int])]);
        var property = new PropertyPattern(node, closing, [ReadId()]);
        var pattern = new TuplePattern(node, [property, new CatchAllPattern(node, slots.Int, null)], pair, testedType: null, binding: null)
        {
            Constituent = pair,
            CorrelatedInput = union,
        };
        var expression = new IsPatternExpression(node, HandBuiltRefinements.Local(union), pattern, slots.Refinements.Bool);
        using var bases = SlotBases.Enter(ModelWithTest(union, pattern).Model);

        Assert.Contains(" is ({ ǀCopy: { ǀRef_Id: 0 } }, var _)", PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APropertyPatternNamingATupleElementReadsACopy()
    {
        var node = HandBuiltModel.Node();
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var pair = new TupleType([optional, slots.Int]);
        var property = new PropertyPattern(node, closing, [ReadId()]);
        var field = pair.PositionalFields[0];
        var item = new PropertySubpattern(node, field.Name, property, optional, new FieldResult(field, pair, []));
        var pattern = new PropertyPattern(node, pair, [item]);
        var expression = new IsPatternExpression(node, HandBuiltRefinements.Local(pair), pattern, slots.Refinements.Bool);
        using var bases = SlotBases.Enter(ModelWithTest(pair, pattern).Model);

        Assert.Equal("value is { Item1: { ǀCopy: { ǀRef_Id: 0 } } }", PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [Trait("Tier", "2")]
    public void AListElementTypeBindingCapturesTheSnapshotAfterItsGetter(bool optional, bool switched)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        IMistType element = optional ? new UnionType([closing, slots.Refinements.Built.Type("Void")]) : closing;
        var array = SizedSequenceTypes.ArrayOf(element, length: null);
        var next = new Property("Next", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(next);
        var test = new TypeTestPattern(HandBuiltModel.Node(), closing, new LocalVariable("bound", closing));
        var property = new PropertyPattern(HandBuiltModel.Node(), closing, [Read(next.Name, new PropertyResult(next, root, []))]);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [test, property]);
        var list = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(both, IsSlice: false, element)], array);
        var scrutinee = HandBuiltRefinements.Local(array);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), array, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), list, null, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, list, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(array, list).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        var separator = switched ? "when" : "&&";
        Assert.Contains($"and var __e1 and {{ ǀProp_Next: 0 }}{(optional ? " }" : "")} }}] {separator} __e1.ǀCopy is var bound", emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APatternCanReadTheSamePropertyUsedThroughAnAbstractConstraint()
    {
        var owner = Generic(new AbstractType("Counter<>", "Probe", new Scope(null), null, null));
        var closing = slots.Closed(owner, UnknownType.Instance);
        var property = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
            Setter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        owner.PropertiesList.Add(property);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(closing));
        var target = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(parameter, "item"), property.Name, slots.Int,
            member: new PropertyResult(property, owner, [closing]));
        var write = new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(slots.Int, 1), slots.Int);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), closing, [Read(property.Name, new PropertyResult(property, owner, []))]);

        using var bases = SlotBases.Enter(ModelWithTest(closing, pattern, new ExpressionStatement(write)).Model);

        var lines = EmitForwarders(owner);
        Assert.Contains("int this[Counterǀ1ǀAny.ǀSlot_0 ǀslot] { get; set; }", lines);
        Assert.Contains("int ǀProp_Count => this[default(ǀSlot_0)];", lines);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsAFieldReadOnlyByANamedRefinement()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var zero = new RefinedType(closing, HandBuiltModel.Node(), "Zero") { Predicate = members };
        var refined = new TypeTestPattern(HandBuiltModel.Node(), zero, null, refinement: members);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing), refined, slots.Refinements.Bool);
        using var bases = SlotBases.Enter(ModelWithTest(closing, refined).Model);

        Assert.Same(id, Assert.Single(SlotBases.Forwards(root)).Member);
        Assert.Contains("{ ǀRef_Id: 0 }", PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [Trait("Tier", "2")]
    public void BooleanTestsOfAnOptionalStructUseTheCapturedReceiver(bool switched, bool narrowedBeforeGuard)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var word = new Field("Word", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root };
        root.FieldsList.Add(word);
        var regex = new RegexPattern(HandBuiltModel.Node(), word.Type, "word");
        var readWord = new PropertySubpattern(HandBuiltModel.Node(), word.Name, regex, word.Type, new FieldResult(word, root, []));
        var first = new PropertyPattern(HandBuiltModel.Node(), closing, [readWord]);
        var second = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [first, second]);
        var negated = new NegatedPattern(HandBuiltModel.Node(), optional, both);
        var inline = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(), closing, narrowedBeforeGuard ? [inline, negated] : [negated, inline]);
        var scrutinee = HandBuiltRefinements.Local(optional);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), optional, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), pattern, null, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(optional, pattern).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        if(narrowedBeforeGuard)
        {
            Assert.StartsWith("(value?.ǀCopy is { ǀRef_Id: 0 } and var __e1 &&", emitted);
            Assert.Contains("__e1 is { ǀRef_Word: var", emitted);
            Assert.Contains("__e1 is { ǀRef_Id: 0 }", emitted);
        }
        else
        {
            var original = switched ? "__e2" : "__e1";
            var working = switched ? "__e3" : "__e2";
            Assert.Contains($"(var {original}, var {working} and {{ ǀRef_Id: 0 }})", emitted);
            Assert.Contains($"{original}?.ǀCopy is {{ ǀRef_Word: var", emitted);
            Assert.Contains($"{original}?.ǀCopy is {{ ǀRef_Id: 0 }}", emitted);
        }
    }
}