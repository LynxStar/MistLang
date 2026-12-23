using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
    private readonly HandBuiltSlots slots = new();
    private readonly StructType root;
    private readonly Field id;

    public NominalBasePropertyPatternTests()
    {
        root = (StructType)Generic(HandBuiltModel.Struct("Root<>"));
        id = new Field("Id", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root };
        root.FieldsList.Add(id);
    }

    [Theory]
    [InlineData(false, false, "ǀRef_Id")]
    [InlineData(false, true, null)]
    [InlineData(true, false, null)]
    [Trait("Tier", "1")]
    public void OnlyTheNominalBaseUsesTheForwarderName(bool literal, bool routed, string? expected)
    {
        var closing = slots.Closed(root, literal ? slots.Literal(4) : UnknownType.Instance);
        var read = ReadId();
        var pattern = new PropertyPattern(HandBuiltModel.Node(), closing, [read]);
        using var routes = SlotRoutes.Enter(routed ? root.TypeParametersList : []);
        using var bases = SlotBases.Enter([root], []);

        Assert.Equal(expected, BaseMembers.PatternForwarder(SlotBases.Matched(pattern), read.Member));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsFieldsAndPropertiesReadOnlyByPatterns()
    {
        var count = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(count);
        var closing = slots.Closed(root, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing,
            [ReadId(), Read("Count", new PropertyResult(count, root, []))]);

        using var bases = SlotBases.Enter(ModelWithTest(closing, members).Model);

        Assert.Collection(SlotBases.Forwards(root), forward => Assert.Same(id, forward.Member), forward => Assert.Same(count, forward.Member));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APatternReadsAnInheritedPropertyWithoutForwardingItsPrivateSetter()
    {
        var ancestor = HandBuiltModel.Class("Ancestor");
        var derived = (ClassType)Generic(HandBuiltModel.Class("Derived<>"));
        derived.BaseType = ancestor;
        var property = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = ancestor,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
            Setter = new PropertyAccessor { Accessibility = Accessibility.Private },
        };
        ancestor.PropertiesList.Add(property);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(property.Name, new PropertyResult(property, ancestor, []))]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern).Model);
        var lines = EmitForwarders(derived);

        Assert.Contains("int ǀProp_Count { get; }", lines);
        Assert.Contains("int Derivedǀ1ǀAny.ǀProp_Count { get => this.Count; }", lines);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APropertyReadByAPatternKeepsTheSetterNeededByAnAssignment()
    {
        var property = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
            Setter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(property);
        var subject = slots.Closed(root, UnknownType.Instance);
        var result = new PropertyResult(property, root, []);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(property.Name, result)]);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), property.Name, slots.Int, member: result);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(slots.Int, 1), slots.Int);

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern, new ExpressionStatement(assignment)).Model);
        var lines = EmitForwarders(root);

        Assert.Contains("int ǀProp_Count { get; set; }", lines);
        Assert.Contains("int Rootǀ1ǀAny.ǀProp_Count { get => this.Count; set => this.Count = value; }", lines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsInheritedFieldsWhenTheNominalBaseFixesTheirDeclaringClosing(bool isStruct)
    {
        var ancestor = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Ancestor<>") : HandBuiltModel.Class("Ancestor<>"));
        var derived = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Derived<>") : HandBuiltModel.Class("Derived<>"));
        var inherited = slots.Closed(ancestor, slots.Literal(4));
        derived.BaseType = inherited;
        var field = new Field("Inherited", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.Add(field);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var read = Read(field.Name, new FieldResult(field, ancestor, [inherited]));
        var property = new PropertyPattern(HandBuiltModel.Node(), subject, [read]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, property).Model);

        Assert.Same(field, Assert.Single(SlotBases.Forwards(derived)).Member);
        Assert.Equal("ǀRef_Inherited", BaseMembers.PatternForwarder(SlotBases.Matched(property), read.Member));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Tier", "2")]
    public void DiscoveryPreparesTheStructAncestorCopyForPropertyReads(bool literal, bool headed)
    {
        var leaf = (StructType)Generic(HandBuiltModel.Struct("Leaf<>"));
        var inherited = slots.Closed(root, leaf.TypeParametersList[0]);
        leaf.BaseType = inherited;
        var tested = slots.Closed(root, literal ? slots.Literal(4) : UnknownType.Instance);
        var subject = slots.Closed(leaf, UnknownType.Instance);
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null);
        var members = new PropertyPattern(HandBuiltModel.Node(), headed ? tested : subject, [ReadId(inherited)], null, headed ? test : null);
        Pattern pattern = headed ? members : new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, members]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern).Model);

        Assert.Same(tested, SlotBases.Matched(members));
        Assert.True(SlotBases.Has(root));
        Assert.Equal(literal ? [] : new[] { id }, SlotBases.Forwards(root).Select(forward => forward.Member));
        Assert.Empty(SlotBases.Forwards(leaf));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void DiscoveryFollowsTheTestedSubjectAcrossGroupedConjuncts(bool isStruct)
    {
        var ancestor = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Ancestor<>") : HandBuiltModel.Class("Ancestor<>"));
        var derived = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Derived<>") : HandBuiltModel.Class("Derived<>"));
        var inherited = slots.Closed(ancestor, derived.TypeParametersList[0]);
        derived.BaseType = inherited;
        var first = new Field("First", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        var second = new Field("Second", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.AddRange([first, second]);
        var tested = slots.Closed(ancestor, UnknownType.Instance);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var inside = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(first.Name, new FieldResult(first, ancestor, [inherited]))]);
        var after = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(second.Name, new FieldResult(second, ancestor, [inherited]))]);
        var group = new ConjunctionPattern(HandBuiltModel.Node(), subject, [new TypeTestPattern(HandBuiltModel.Node(), tested, null), inside]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), subject, [group, after]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, conjunction).Model);

        Assert.Same(tested, SlotBases.Matched(inside));
        Assert.Same(isStruct ? subject : tested, SlotBases.Matched(after));
        Assert.Equal(isStruct ? [first] : new[] { first, second }, SlotBases.Forwards(ancestor).Select(forward => forward.Member));
        Assert.Equal(isStruct ? [second] : Array.Empty<Field>(), SlotBases.Forwards(derived).Select(forward => forward.Member));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [Trait("Tier", "2")]
    public void OnlyInlineDisjunctionsCarryTheirCommonSubjectToTheNextConjunct(bool isStruct, bool hoisted, bool literalAlternative)
    {
        var ancestor = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Ancestor<>") : HandBuiltModel.Class("Ancestor<>"));
        var derived = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Derived<>") : HandBuiltModel.Class("Derived<>"));
        var inherited = slots.Closed(ancestor, derived.TypeParametersList[0]);
        derived.BaseType = inherited;
        var label = new Field("Label", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        var other = new Field("Other", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.AddRange([label, other]);
        var tested = slots.Closed(ancestor, UnknownType.Instance);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null);
        var after = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(other.Name, new FieldResult(other, ancestor, [inherited]))]);
        Pattern first = test;
        if(hoisted)
        {
            var regex = new RegexPattern(HandBuiltModel.Node(), label.Type, "a+");
            var read = new PropertySubpattern(HandBuiltModel.Node(), label.Name, regex, label.Type, new FieldResult(label, ancestor, [inherited]));
            first = new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, new PropertyPattern(HandBuiltModel.Node(), subject, [read])]);
        }

        var alternative = literalAlternative ? slots.Closed(ancestor, slots.Literal(4)) : tested;
        var either = new DisjunctionPattern(HandBuiltModel.Node(), subject, [first, new TypeTestPattern(HandBuiltModel.Node(), alternative, null)]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), subject, [either, after]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, conjunction).Model);

        Assert.Same(isStruct || hoisted ? subject : tested, SlotBases.Matched(after));
        Assert.Contains(SlotBases.Forwards(isStruct || hoisted ? derived : ancestor), forward => ReferenceEquals(other, forward.Member));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AHoistedPropertyConjunctReadsTheAncestorTestedInItsOwnBranch(bool negated)
    {
        var ancestor = (ClassType)Generic(HandBuiltModel.Class("Ancestor<>"));
        var derived = (ClassType)Generic(HandBuiltModel.Class("Derived<>"));
        var inherited = slots.Closed(ancestor, derived.TypeParametersList[0]);
        derived.BaseType = inherited;
        var label = new Field("Label", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.Add(label);
        var tested = slots.Closed(ancestor, UnknownType.Instance);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null);
        var read = new PropertySubpattern(HandBuiltModel.Node(), label.Name, new RegexPattern(HandBuiltModel.Node(), label.Type, "a+"),
            label.Type, new FieldResult(label, ancestor, [inherited]));
        var property = new PropertyPattern(HandBuiltModel.Node(), subject, [read]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, property]);
        Pattern branch = negated
            ? new NegatedPattern(HandBuiltModel.Node(), subject, conjunction)
            : new DisjunctionPattern(HandBuiltModel.Node(), subject, [conjunction, new CatchAllPattern(HandBuiltModel.Node(), subject, null)]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, branch).Model);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), branch, slots.Refinements.Bool);

        var emitted = PropertyPatternEmissionTests.Emit(expression);

        Assert.Contains("is object and Probe.Ancestorǀ1ǀAny) && (((Probe.Ancestorǀ1ǀAny)(object)__e1) is { ǀRef_Label: var __e2 } &&", emitted);
        Assert.Same(label, Assert.Single(SlotBases.Forwards(ancestor)).Member);
        Assert.Empty(SlotBases.Forwards(derived));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [Trait("Tier", "2")]
    public void AHoistedPropertyConjunctKeepsItsDerivedOnlyMember(bool nominal, bool literalAncestor, bool testBeforeGuard)
    {
        var ancestor = (ClassType)Generic(HandBuiltModel.Class("Ancestor<>"));
        var derived = (ClassType)Generic(HandBuiltModel.Class("Derived<>"));
        derived.BaseType = slots.Closed(ancestor, derived.TypeParametersList[0]);
        var own = new Property("Own", slots.Refinements.String, DeclarationFragments.Public) { DeclaringType = derived };
        derived.PropertiesList.Add(own);
        var tested = slots.Closed(ancestor, literalAncestor ? slots.Literal(4) : UnknownType.Instance);
        var subject = slots.Closed(derived, nominal ? UnknownType.Instance : slots.Literal(4));
        var read = new PropertySubpattern(HandBuiltModel.Node(), own.Name, new RegexPattern(HandBuiltModel.Node(), own.Type, "a+"),
            own.Type, new PropertyResult(own, derived, []));
        var property = new PropertyPattern(HandBuiltModel.Node(), subject, [read]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null);
        Pattern first = testBeforeGuard ? property : new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, property]);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), subject, [first, new CatchAllPattern(HandBuiltModel.Node(), subject, null)]);
        Pattern pattern = testBeforeGuard ? new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, either]) : either;

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern).Model);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        var ancestorTest = literalAncestor ? "Probe.Ancestor<Const_4>" : "object and Probe.Ancestorǀ1ǀAny";
        var name = nominal ? "ǀProp_Own" : "Own";
        var receiver = testBeforeGuard ? "((Probe.Derivedǀ1ǀAny)(object)__e1)" : "__e1";

        Assert.Contains(testBeforeGuard ? $"is {ancestorTest} and var __e1" : $"__e1 is {ancestorTest}) &&", emitted);
        Assert.Contains($"{receiver} is {{ {name}: var __e2 }} &&", emitted);
        Assert.Empty(SlotBases.Forwards(ancestor));
        Assert.Equal(nominal ? [own] : Array.Empty<Property>(), SlotBases.Forwards(derived).Select(forward => forward.Member));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADisjunctionWithRuntimeSlotChecksKeepsTheSubjectForTheFollowingProperty()
    {
        var ancestor = (ClassType)Generic(HandBuiltModel.Class("Ancestor<>"));
        var derived = (ClassType)Generic(HandBuiltModel.Class("Derived<>"));
        foreach(var type in new[] { ancestor, derived })
        {
            type.TypeParametersList.Add(new TypeParameter("M", 1, type.Scope, type) { IsDependent = true, Domain = (MistType)slots.Int });
        }

        var inherited = slots.Closed(ancestor, [.. derived.TypeParametersList]);
        derived.BaseType = inherited;
        var first = new Field("First", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        var other = new Field("Other", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.AddRange([first, other]);
        var parameter = slots.Dependent("K");
        var tested = slots.Closed(ancestor, UnknownType.Instance, parameter);
        var subject = slots.Closed(derived, UnknownType.Instance, parameter);
        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null);
        var inside = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(first.Name, new FieldResult(first, ancestor, [inherited]))]);
        var after = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(other.Name, new FieldResult(other, ancestor, [inherited]))]);
        var branch = new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, inside]);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), subject, [branch, new TypeTestPattern(HandBuiltModel.Node(), tested, null)]);
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(), subject, [either, after]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern).Model);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool);

        var emitted = PropertyPatternEmissionTests.Emit(expression);

        Assert.Same(tested, SlotBases.Matched(inside));
        Assert.Same(subject, SlotBases.Matched(after));
        Assert.Same(first, Assert.Single(SlotBases.Forwards(ancestor)).Member);
        Assert.Same(other, Assert.Single(SlotBases.Forwards(derived)).Member);
        Assert.Contains("is var __e1 and { ǀRef_Other: 0 } &&", emitted);
        Assert.Contains("is { ǀRef_First: 0 }", emitted);
        Assert.Contains(".ǀM ==", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void APropertyPatternReadsTheStoredStructAndBindsAnIndependentValue(bool switched)
    {
        var property = new Property("Next", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(property);
        var subject = slots.Closed(root, UnknownType.Instance);
        var scrutinee = HandBuiltRefinements.Local(subject, "value");
        var whole = new LocalVariable("whole", subject);
        var members = new PropertyPattern(HandBuiltModel.Node(), subject,
            [Read(property.Name, new PropertyResult(property, root, []))], whole);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), subject, new LocalVariable("fallback", subject));
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), members, null, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, members, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(subject, members).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        if(switched)
        {
            Assert.Contains("value switch { { ǀProp_Next: 0 } __e1 when __e1.ǀCopy is var whole", emitted);
            Assert.Contains("{ ǀCopy: var fallback } => 0", emitted);
        }
        else
        {
            Assert.Equal("(value is { ǀProp_Next: 0 } __e1 && __e1.ǀCopy is var whole)", emitted);
        }

        Assert.Equal("value.ǀCopy", PropertyPatternEmissionTests.Emit(scrutinee));
    }

    [Theory]
    [InlineData(false, false, "value")]
    [InlineData(true, false, "value.ǀCopy")]
    [InlineData(false, true, "items[0].ǀCopy")]
    [Trait("Tier", "2")]
    public void ATypeBindingCopiesAfterTheStructuralMemberReadsInItsConjunction(bool byRef, bool arrayElement, string receiver)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var binding = new LocalVariable("bound", closing);
        var tested = new TypeTestPattern(HandBuiltModel.Node(), closing, binding);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [tested, members]);
        Expression scrutinee = HandBuiltRefinements.Read(new LocalVariable("value", closing) { IsRef = byRef });
        if(arrayElement)
        {
            var array = slots.Closed(slots.Array, closing, slots.Literal(1));
            var items = HandBuiltRefinements.Local(array, "items");
            scrutinee = new IndexExpression(HandBuiltModel.Node(), items, HandBuiltModel.Literal(slots.Int, 0), closing);
        }

        var expression = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, both, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(closing, both).Model);

        Assert.Equal($"({receiver} is object and Probe.Rootǀ1ǀAny and var __e1 and {{ ǀRef_Id: 0 }} && __e1.ǀCopy is var bound)",
            PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABoxedSubjectIsCopiedBeforeStructuralReadsAndBoundAfterThem()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var subject = slots.Refinements.Built.Type("Object");
        var tested = new TypeTestPattern(HandBuiltModel.Node(), closing, new LocalVariable("bound", closing));
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [tested, members]);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject), both, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(subject, both).Model);

        Assert.Equal("(value is Probe.Rootǀ1ǀAny { ǀCopy: object and Probe.Rootǀ1ǀAny and var __e1 and { ǀRef_Id: 0 } } && __e1.ǀCopy is var bound)",
            PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Tier", "2")]
    public void GroupedBoxedConjunctsShareOneReceiverBeforeBinding(bool optional, bool groupOnRight)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var built = slots.Refinements.Built;
        IMistType subject = optional ? new UnionType([closing, built.Type("Void")]) : built.Type("Object");
        var next = new Property("Next", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(next);
        var test = new TypeTestPattern(HandBuiltModel.Node(), closing, new LocalVariable("bound", closing));
        var first = new PropertyPattern(HandBuiltModel.Node(), closing, [Read(next.Name, new PropertyResult(next, root, []))]);
        var second = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var group = new ConjunctionPattern(HandBuiltModel.Node(), closing, groupOnRight ? [first, second] : [test, first]);
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(), closing, groupOnRight ? [test, group] : [group, second]);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject), pattern, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(subject, pattern).Model);

        var inner = "object and Probe.Rootǀ1ǀAny and var __e1 and { ǀProp_Next: 0 } and { ǀRef_Id: 0 }";
        var matched = optional ? $"value?.ǀCopy is {inner}" : $"value is Probe.Rootǀ1ǀAny {{ ǀCopy: {inner} }}";
        Assert.Equal($"({matched} && __e1.ǀCopy is var bound)", PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void OptionalStructMembersMatchOnACopyAndPreserveAbsence(bool switched)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var empty = slots.Refinements.Built.Type("Void");
        var optional = new UnionType([closing, empty]);
        var scrutinee = HandBuiltRefinements.Local(optional);
        var absent = new TypeTestPattern(HandBuiltModel.Node(), empty, null) { TestsAbsence = true };
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), optional, [absent, members]);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), optional, null);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), either, null, HandBuiltModel.Literal(slots.Int, 1)),
                    new SwitchArm(HandBuiltModel.Node(), fallback, null, HandBuiltModel.Literal(slots.Int, 0))], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, either, slots.Refinements.Bool);

        var declaration = HandBuiltSlots.Declare(scrutinee.Local, HandBuiltRefinements.Local(closing, "source"));
        using var bases = SlotBases.Enter(ModelWithTest(optional, either, declaration).Model);

        Assert.Equal(switched ? "value?.ǀCopy switch { null or { ǀRef_Id: 0 } => 1, var _ => 0 }" : "value?.ǀCopy is null or { ǀRef_Id: 0 }",
            PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OptionalStructConjunctsReadTheSameCopyAsEitherTypeTestBranch()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var next = new Property("Next", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(next);
        var first = new DisjunctionPattern(HandBuiltModel.Node(), closing, [branch(1), branch(7)]);
        var last = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(), closing, [first, last]);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(optional), pattern, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(optional, pattern).Model);

        Assert.Equal("value?.ǀCopy is (object and Probe.Rootǀ1ǀAny and { ǀProp_Next: 1 } or object and Probe.Rootǀ1ǀAny and { ǀProp_Next: 7 }) and { ǀRef_Id: 0 }",
            PropertyPatternEmissionTests.Emit(expression));

        ConjunctionPattern branch(int expected)
        {
            var comparison = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, expected));
            var read = new PropertySubpattern(HandBuiltModel.Node(), next.Name, comparison, slots.Int, new PropertyResult(next, root, []));
            return new ConjunctionPattern(HandBuiltModel.Node(), closing,
                [new TypeTestPattern(HandBuiltModel.Node(), closing, null), new PropertyPattern(HandBuiltModel.Node(), closing, [read])]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AWholeOptionalBindingCapturesTheStructBeforeAnyGetterRuns(bool switched)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), optional, new LocalVariable("matched", optional));
        var guard = HandBuiltRefinements.Local(slots.Refinements.Bool, "guard");
        var scrutinee = HandBuiltRefinements.Local(optional);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [fallback, members]);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), members, guard, HandBuiltModel.Literal(slots.Int, 1)),
                    new SwitchArm(HandBuiltModel.Node(), fallback, null, HandBuiltModel.Literal(slots.Int, 0))], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, both, slots.Refinements.Bool);

        var declaration = HandBuiltSlots.Declare(scrutinee.Local, HandBuiltRefinements.Local(closing, "source"));
        using var bases = SlotBases.Enter(ModelWithTest(optional, both, declaration).Model);

        const string receiver = "(value switch { var __e1 => (__e1?.ǀCopy, __e1?.ǀCopy) })";
        var test = switched ? "switch { (_, { ǀRef_Id: 0 }) when new bool?(true).GetValueOrDefault() && guard => 1, (var matched, _) => 0 }" : "is (var matched, { ǀRef_Id: 0 })";
        Assert.Equal($"{receiver} {test}", PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstantComparisonGuardLetsASwitchReadTheStoredReceiver()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), closing, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        var guard = new BinaryExpression(HandBuiltModel.Node(), one, BinaryOperatorKind.Equal, one, slots.Refinements.Bool);
        var expression = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing),
            [new SwitchArm(HandBuiltModel.Node(), members, guard, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int);

        using var bases = SlotBases.Enter(ModelWithTest(closing, members).Model);

        Assert.Equal("value switch { { ǀRef_Id: 0 } when new bool?(true).GetValueOrDefault() && 1 == 1 => 1, var _ => 0 }", PropertyPatternEmissionTests.Emit(expression));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AHoistedBooleanBranchTestsItsOwnStructValue()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var word = new Field("Word", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root };
        root.FieldsList.Add(word);
        var regex = new RegexPattern(HandBuiltModel.Node(), word.Type, "word");
        var readWord = new PropertySubpattern(HandBuiltModel.Node(), word.Name, regex, word.Type, new FieldResult(word, root, []));
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId(), readWord]);
        var negated = new NegatedPattern(HandBuiltModel.Node(), closing, members);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing), negated, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(closing, negated).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        Assert.StartsWith("(value is var __e1 && (__e1.ǀCopy is var __e2 &&", emitted);
        Assert.Contains("__e2 is { ǀRef_Id: 0, ǀRef_Word: var __e3 }", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void ReadonlyAndGuardedSwitchSubjectsAreReadAsValues(bool switched)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var subject = new LocalVariable("value", closing) { IsRef = !switched, IsReadonly = !switched };
        var reference = HandBuiltRefinements.Read(subject);
        var guard = HandBuiltRefinements.Local(slots.Refinements.Bool, "guard");
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), closing, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), reference,
                [new SwitchArm(HandBuiltModel.Node(), pattern, guard, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), reference, pattern, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(closing, pattern).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        Assert.StartsWith(switched ? "value.ǀCopy switch { { ǀRef_Id: 0 } when new bool?(true).GetValueOrDefault() && guard" : "value.ǀCopy is { ǀRef_Id: 0 }", emitted);
    }

    private MemberType Generic(MemberType type)
    {
        type.Modifiers = DeclarationFragments.Public;
        return HandBuiltSlots.Generic(type, "N", slots.Int);
    }

    private PropertySubpattern ReadId(params ConstructedType[] path)
    {
        return Read("Id", new FieldResult(id, root, path));
    }

    private PropertySubpattern Read(string name, LookupResult member)
    {
        var zero = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        return new PropertySubpattern(HandBuiltModel.Node(), name, zero, slots.Int, member);
    }

    private static IEnumerable<string> EmitForwarders(MemberType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var answered = false;
        SlotBaseEmitter.EmitDeclaration(type, "public", writer, diagnostics);
        SlotBaseEmitter.EmitAnswers(type, writer, diagnostics, ref answered);
        Assert.False(diagnostics.HasErrors);
        return writer.ToString().Split('\n').Select(line => line.Trim());
    }

    private HandBuiltModel ModelWithTest(IMistType subject, Pattern pattern, params Statement[] then)
    {
        var built = new HandBuiltModel();
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", built.Type("Void"), [], DeclarationFragments.Public)
            {
                Body = HandBuiltModel.Block([new ExpressionStatement(expression), .. then]),
            },
        });
        return built;
    }
}