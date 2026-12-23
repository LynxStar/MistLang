using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A property of a value-routed abstract that `with` blocks map to different members at different closings is answered
/// by the member of the closing the value holds, wherever the program reads it, writes it or counts by it
/// (runtime-dependent-values Requirement 11.2).
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosingPropertyEmissionTests
{
    private const string Key = "new Probe.IA.Count\u01C0At(1)";

    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType contract;
    private readonly TypeParameter slot;
    private readonly Property count;
    private readonly Property first;
    private readonly Indexer element;

    public ClosingPropertyEmissionTests()
    {
        contract = new AbstractType("IA<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        slot = new TypeParameter("N", 0, contract.Scope, contract) { IsDependent = true, Domain = (MistType)slots.Int };
        contract.TypeParametersList.Add(slot);
        TypeParameterDomainResolver.ProjectValues(contract);
        count = Declare(contract, "Count");
        first = Declare(contract, "First");
        element = new Indexer(slots.Int, [new Parameter("i", slots.Int)], DeclarationFragments.Public) { DeclaringType = contract, Getter = new PropertyAccessor() };
    }

    [Fact]
    public void EachClosingReadsAndWritesTheMemberItsMappingNames()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var both = Mapped(HandBuiltModel.Class("Both"), (1, "A"), (2, "B"));
        using var properties = ClosingProperties.Enter([both]);

        var answers = Answers(both);

        Assert.Contains("int Probe.IA.this[Probe.IA.Count\u01C0At __at]", answers);
        Assert.Contains("get { if(__at.Admits(1)) { return this.A; } return this.B; }", answers);
        Assert.Contains("set { if(__at.Admits(1)) { this.A = value; return; } this.B = value; return; }", answers);
    }

    [Fact]
    public void AClosingNoMappingNamesKeepsTheTypesOwnMember()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var both = Mapped(HandBuiltModel.Class("Both"), (2, "B"));
        both.BaseAbstractTypes.Add(At(1));
        _ = Declare(both, "Count");
        using var properties = ClosingProperties.Enter([both]);

        Assert.Contains("get { if(__at.Admits(1)) { return this.Count; } return this.B; }", Answers(both));
    }

    [Theory]
    [InlineData(false, "A")]
    [InlineData(true, "Count")]
    public void AClosingNamedAgainKeepsTheInheritedMappingUntilAMemberBelowItFillsTheProperty(bool fills, string answer)
    {
        using var routes = SlotRoutes.Enter([slot]);
        var parent = Mapped(HandBuiltModel.Class("Parent"), (1, "A"), (2, "B"));
        var middle = HandBuiltModel.Class("Middle", parent);
        _ = Declare(fills ? middle : parent, "Count");
        var again = HandBuiltModel.Class("Again", middle);
        again.BaseAbstractTypes.Add(At(1));
        using var properties = ClosingProperties.Enter([parent, again]);

        Assert.Contains($"get {{ if(__at.Admits(1)) {{ return this.{answer}; }} return this.B; }}", Answers(again));
    }

    [Fact]
    public void AnInheritedMappingAnswersItsClosingUntilAClassNamesTheClosingAgain()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var parent = Mapped(HandBuiltModel.Class("Parent"), (1, "A"));
        var child = Mapped(HandBuiltModel.Class("Child", parent), (2, "B"));
        var again = HandBuiltModel.Class("Again", child);
        again.BaseAbstractTypes.Add(At(1));
        _ = Declare(again, "Count");
        using var properties = ClosingProperties.Enter([child, again]);

        Assert.Contains(Answers(child), line => line.StartsWith("get", StringComparison.Ordinal) && line.Contains("return this.A;") && line.Contains("return this.B;"));
        Assert.Contains(Answers(again), line => line.StartsWith("get", StringComparison.Ordinal) && line.Contains("return this.Count;") && line.Contains("return this.B;"));
    }

    [Fact]
    public void APropertyWithOneAnswerOrAnAbstractClosedOnlyByLiteralsStaysAPlainProperty()
    {
        var one = Mapped(HandBuiltModel.Class("One"), (1, "A"), (2, "A"));
        var two = Mapped(HandBuiltModel.Class("Two"), (1, "A"), (2, "B"));

        using(ClosingProperties.Enter([two]))
        {
            Assert.False(ClosingProperties.IsKeyed(count));
        }

        using var routes = SlotRoutes.Enter([slot]);
        using var properties = ClosingProperties.Enter([one]);

        Assert.False(ClosingProperties.IsKeyed(count));
        Assert.Equal("a.Count", ValueRouteProbes.Emit(Read(count)));
    }

    [Fact]
    public void ATypeThatReachesNoValueRoutedAbstractKeepsItsMembersUnread()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var plain = HandBuiltModel.Class("Plain");
        plain.Owe(new Unread(), MemberParts.Declarations);

        using var properties = ClosingProperties.Enter([plain]);

        Assert.True(plain.OwesDeclarations);
    }

    [Fact]
    public void APropertyPatternTestsItsMembersInTheOrderTheyAreWritten()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();

        Assert.Equal($"(a is {{ }} __e1 && (__e1[{Key}] is 0) && (__e1 is {{ First: 5 }}))", Tested(Members((count, 0), (first, 5))));
        Assert.Equal($"(a is {{ First: 5 }} __e1 && (__e1[{Key}] is 0))", Tested(Members((first, 5), (count, 0))));
    }

    [Fact]
    public void AListPatternTakesItsLengthFromTheClosing()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();

        Assert.Equal($"(a is {{ }} __e1 && (__e1[{Key}] is var __e2 && __e2 == 2 && (__e1[1] is 7)))", Tested(Listed(null, 7)));
    }

    [Fact]
    public void AnIndexFromTheEndCountsByTheClosing()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var last = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, HandBuiltModel.Literal(slots.Int, 1L), slots.Int);
        var read = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(At(1), "a"), last, slots.Int)
        {
            Indexer = element,
            FromEnd = new CountedIndexer(element, slots.Int, count),
        };

        Assert.Equal($"a[a[{Key}] - 1]", ValueRouteProbes.Emit(read));
    }

    [Fact]
    public void AlternativesThatRepeatAMemberReadItOnce()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var either = new DisjunctionPattern(HandBuiltModel.Node(), At(1), [Members((count, 1)), Members((count, 3))]);

        AssertSharesCount(Tested(either), reads: 2);
    }

    [Fact]
    public void AConjunctionThatBindsAMemberItTestedBindsTheValueItTested()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var bound = new CatchAllPattern(HandBuiltModel.Node(), slots.Int, new LocalVariable("c", slots.Int));
        var both = new ConjunctionPattern(HandBuiltModel.Node(), At(1), [Members((count, 1)), Members(bound)]);

        Assert.Equal($"(default(bool) is var __e1 && default(int)! is var __e2 && (a is {{ }} __e3 and {{ }} __e4 && ({Shared("__e3")} is 1) && ({Shared("__e4")} is var c)))", Tested(both));
    }

    [Fact]
    public void ArmsThatRepeatAMemberReadItOnce()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();

        var emitted = Chosen(At(1), Members((count, 1)), Members((count, 3)));

        Assert.StartsWith("(a is var __e3 && default(bool) is var __e1 && default(int)! is var __e2 ? __e3 : default!) switch", emitted, StringComparison.Ordinal);
        AssertSharesCount(emitted, reads: 2);
    }

    [Fact]
    public void AnArmForAbsenceLeavesTheOtherArmsOneRead()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var optional = new UnionType([At(1), new HandBuiltModel().Type("Void")]);
        var absent = new TypeTestPattern(HandBuiltModel.Node(), new HandBuiltModel().Type("Void"), null) { TestsAbsence = true };

        var emitted = Chosen(optional, absent, Members((count, 1)), Members((count, 3)));

        Assert.Contains("{ null => 0, ", emitted, StringComparison.Ordinal);
        AssertSharesCount(emitted, reads: 2);
    }

    [Fact]
    public void ArmsOverAUnionShareTheReadOfOneConstituent()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var union = new UnionType([At(1), HandBuiltModel.Class("Other")]);

        AssertSharesCount(Chosen(union, held(1), held(3)), reads: 2);

        ConjunctionPattern held(long value)
        {
            var test = new TypeTestPattern(HandBuiltModel.Node(), At(1), null, At(1)) { UnionInput = union };
            return new ConjunctionPattern(HandBuiltModel.Node(), At(1), [test, Members((count, value))]) { UnionInput = union };
        }
    }

    [Fact]
    public void AMemberTestedInsideAPatternAndBesideAnotherIsReadOnce()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();

        var emitted = Chosen(At(1), Members((count, 1), (first, 2)), Members((first, 3)));

        Assert.DoesNotContain("First:", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split(".First : ").Length - 1);
    }

    [Fact]
    public void ArmsShareTheReadOfAnElementOfAnArray()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var array = new OwnedTypeArgumentShapes().ArrayOf(At(1));

        AssertSharesCount(Chosen(array, held(1), held(3)), reads: 2);

        ListPattern held(long value)
        {
            return new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(Members((count, value)), IsSlice: false, At(1))], array);
        }
    }

    [Fact]
    public void AStructRunsItsGettersOnTheValueTheArmsTest()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var holder = HandBuiltModel.Struct("Holder");
        var held = Computed(holder, "Held", At(1));
        var size = Computed(holder, "Size", slots.Int);

        var local = Chosen(holder, sized(1, 5), sized(3, 6));
        var copied = Chosen(new HandBuiltModel().Type("Unknown"), sized(1, 5), sized(3, 6));

        Assert.Equal(2, local.Split(" = a.Size : ").Length - 1);
        Assert.Equal(2, local.Split(" = a.Held : ").Length - 1);
        _ = Assert.Single(Regex.Matches(copied, @"default\(Holder\)! is var (__e\d+)"));
        var copy = Regex.Match(copied, @"default\(Holder\)! is var (__e\d+)").Groups[1].Value;
        Assert.Equal(2, copied.Split($" = {copy}.Size : ").Length - 1);
        Assert.Equal(2, copied.Split($" = {copy}.Held : ").Length - 1);

        PropertyPattern sized(long counted, long value)
        {
            return new PropertyPattern(HandBuiltModel.Node(), holder,
            [
                new PropertySubpattern(HandBuiltModel.Node(), held.Name, Members((count, counted)), At(1), new PropertyResult(held, holder, [])),
                new PropertySubpattern(HandBuiltModel.Node(), size.Name, Equal(value), slots.Int, new PropertyResult(size, holder, [])),
            ]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGuardThatReassignsTheStructLocalLeavesTheValueTheArmsTest(bool isRef)
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef);
        var byRef = new Parameter("held", holder, new ParameterModifier(IsReadonly: false, IsRef: true, default, ByRefDirection.Ref));
        var reset = ValueRouteProbes.Static("Reset", slots.Refinements.Bool, byRef);
        var guard = ValueRouteProbes.Call(reset, [], [HandBuiltRefinements.Local(holder, "a")], [holder]);

        var emitted = ValueRouteProbes.Emit(Guarded(holder, guard, tested(1), tested(2)));

        var copy = CopyOf("a", emitted);
        Assert.Contains("Reset(ref a)", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split($" = {copy}.Size : ").Length - 1);
        Assert.Equal(2, emitted.Split($" = {copy}.Held : ").Length - 1);
        Assert.DoesNotContain("a.", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGuardReadsTheStructLocalNoGetterOfThePatternRanOn(bool isRef)
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef);
        var size = holder.PropertiesList.Find(property => property.Name == "Size")!;
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "a"), size.Name, slots.Int, member: new PropertyResult(size, holder, []));
        var guard = new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Equal, HandBuiltModel.Literal(slots.Int, 1L), slots.Refinements.Bool);

        var emitted = ValueRouteProbes.Emit(Guarded(holder, guard, tested(1), tested(2)));

        var copy = CopyOf("a", emitted);
        Assert.Contains(" && a.Size == 1", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split($" = {copy}.Size : ").Length - 1);
        _ = Assert.Single(Regex.Matches(emitted, @"\ba\."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwitchStatementLeavesTheStructLocalItTestsUnchanged(bool isRef)
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef);
        var (writer, diagnostics) = (new CSharpWriter(), new DiagnosticBag());

        BodyEmitter.EmitSwitchArms(Guarded(holder, null, tested(1), tested(2)), _ => { }, writer, diagnostics);

        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.StartsWith("switch (", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split($" = {CopyOf("a", emitted)}.Size : ").Length - 1);
        Assert.DoesNotContain("a.", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwitchThatChoosesALocationNumbersItsArmsInOneSwitchThatSharesTheirReads(bool guarded)
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef: false);
        var guard = guarded ? HandBuiltRefinements.Local(slots.Refinements.Bool, "ready") : null;

        var emitted = Located(holder, [(tested(1), guard), (tested(2), null), (new CatchAllPattern(HandBuiltModel.Node(), holder, null), null)],
            i => HandBuiltRefinements.Local(slots.Int, $"n{i}"));

        var number = NumberOf(emitted);
        var subject = guarded ? CopyOf("a", emitted) : "a";
        Assert.NotEqual(number, subject);
        Assert.Contains($"{number} == 0 ? ref n0 : ref ({number} == 1 ? ref n1 : ref (", emitted, StringComparison.Ordinal);
        _ = Assert.Single(Regex.Matches(emitted, @"(__e\d+) = \w+\.Size : \1").Select(read => read.Value).Distinct());
        Assert.Equal(2, emitted.Split($" = {subject}.Size : ").Length - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnArmThatLendsTheStructItTestsNeverReadsTheNumberOfTheArmAsThatStruct(bool guarded)
    {
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef: false);
        holder.Modifiers = new MemberModifiers { IsOwned = true };
        LocalVariable[] bound = [new("v", holder) { Ownership = OwnershipKind.Borrowed }, new("w", holder) { Ownership = OwnershipKind.Borrowed }];
        var guard = guarded ? HandBuiltRefinements.Local(slots.Refinements.Bool, "ready") : null;

        var emitted = Located(holder, [(whole(0), null), (whole(1), guard), (new CatchAllPattern(HandBuiltModel.Node(), holder, null), null)],
            i => i < 2 ? new LocalReferenceExpression(HandBuiltModel.Node(), bound[i]) : HandBuiltRefinements.Local(holder, "b"));

        Assert.DoesNotContain($"{NumberOf(emitted)}.", emitted, StringComparison.Ordinal);
        Assert.Matches(@"== 0 \? ref a : ref \(__e\d+ == 1 \? ref a : ref \(__e\d+ == 2 \? ref b", emitted);

        PropertyPattern whole(int arm)
        {
            return new PropertyPattern(HandBuiltModel.Node(), holder, ((PropertyPattern)tested(arm + 1)).Subpatterns, bound[arm]);
        }
    }

    [Fact]
    public void AnArmBindsTheLocalItselfThoughAGuardedSwitchTestsACopy()
    {
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, tested) = Counted(isRef: false);
        holder.Modifiers = new MemberModifiers { IsOwned = true };
        var size = holder.PropertiesList.Find(property => property.Name == "Size")!;
        var bound = new LocalVariable("v", holder) { Ownership = OwnershipKind.Borrowed };
        var members = ((PropertyPattern)tested(2)).Subpatterns;
        var read = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), bound), size.Name, slots.Int, member: new PropertyResult(size, holder, []));
        var guard = new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Equal, HandBuiltModel.Literal(slots.Int, 1L), slots.Refinements.Bool);
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "a"),
        [
            new SwitchArm(HandBuiltModel.Node(), tested(1), null, HandBuiltModel.Literal(slots.Int, 0L)),
            new SwitchArm(HandBuiltModel.Node(), new PropertyPattern(HandBuiltModel.Node(), holder, members, bound), guard, read),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), holder, null), null, HandBuiltModel.Literal(slots.Int, 2L)),
        ], slots.Int);

        var emitted = ValueRouteProbes.Emit(choice);

        Assert.Equal(2, emitted.Split($" = {CopyOf("a", emitted)}.Size : ").Length - 1);
        Assert.Contains(" && a.Size == 1 => a.Size", emitted, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(emitted, @"\ba\.").Count);
    }

    [Fact]
    public void ABindingSeesWhatTheGettersOfItsStructMemberWrote()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var part = HandBuiltModel.Struct("Part");
        var size = Computed(part, "Size", slots.Int);
        var holder = HandBuiltModel.Struct("Holder");
        var held = Computed(holder, "Held", At(1));
        var inner = Computed(holder, "Inner", part);
        var sized = new PropertyPattern(HandBuiltModel.Node(), part, Of(part, (size, Equal(1))).Subpatterns, new LocalVariable("p", part));

        var emitted = Chosen(holder, Of(holder, (held, Members((count, 1))), (inner, sized)));

        var cell = Assert.Single(Regex.Matches(emitted, @"default\(Part\)! is var (__e\d+)")).Groups[1].Value;
        Assert.Contains($"(({cell} = a.Inner) is var _", emitted, StringComparison.Ordinal);
        Assert.Contains($"{cell}.Size", emitted, StringComparison.Ordinal);
        Assert.Contains($"{cell} is var p", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AConjunctionBindsAStructOnceEveryOperandHasRunItsGetters()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var holder = HandBuiltModel.Struct("Holder");
        var held = Computed(holder, "Held", At(1));
        var size = Computed(holder, "Size", slots.Int);
        var bound = new PropertyPattern(HandBuiltModel.Node(), holder, Of(holder, (held, Members((count, 1)))).Subpatterns, new LocalVariable("v", holder));
        var both = new ConjunctionPattern(HandBuiltModel.Node(), holder, [bound, Of(holder, (size, Equal(1)))]);

        var emitted = Chosen(holder, both);

        Assert.True(emitted.IndexOf("a is var v", StringComparison.Ordinal) > emitted.IndexOf("a.Size", StringComparison.Ordinal), emitted);
    }

    [Fact]
    public void AnArmAfterAGuardThatWaitsDoesNotReadARefStruct()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var holder = HandBuiltModel.Struct("Holder");
        holder.Modifiers = new MemberModifiers { IsRef = true };
        var held = Computed(holder, "Held", At(1));
        var tested = HandBuiltRefinements.Local(holder, "a");

        var emitted = ValueRouteProbes.Emit(new SwitchExpression(HandBuiltModel.Node(), tested,
            [arm(holding(1), Waits(), 0), arm(new DisjunctionPattern(HandBuiltModel.Node(), holder, [holding(2), holding(3)]), null, 1), arm(new CatchAllPattern(HandBuiltModel.Node(), holder, null), null, 2)], slots.Int));

        var waits = emitted.IndexOf("await ", StringComparison.Ordinal);
        Assert.True(waits > 0, emitted);
        var copy = CopyOf("a", emitted);
        Assert.Contains($" = {copy}.Held : ", emitted[..waits], StringComparison.Ordinal);
        Assert.DoesNotContain($"{copy}.Held", emitted[waits..], StringComparison.Ordinal);
        Assert.DoesNotContain("a.Held", emitted, StringComparison.Ordinal);

        SwitchArm arm(Pattern pattern, Expression? guard, long result)
        {
            return new SwitchArm(HandBuiltModel.Node(), pattern, guard, HandBuiltModel.Literal(slots.Int, result));
        }

        PropertyPattern holding(long value)
        {
            return new PropertyPattern(HandBuiltModel.Node(), holder,
                [new PropertySubpattern(HandBuiltModel.Node(), held.Name, Members((count, value)), At(1), new PropertyResult(held, holder, []))]);
        }
    }

    [Fact]
    public void ArmsShareTheReadOfASpanMember()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, held) = RefStruct("Holder");
        var span = new ConstructedType(RefStruct("Span<>").Type, [slots.Int]);
        var items = Computed(holder, "Items", span);

        var emitted = Chosen(holder, listing(1), listing(3));

        var cell = Regex.Match(emitted, @"default\(bool\) is var (__e\d+) && \(false \? a\.Items : default\(Probe\.Span<int>\)!\) is var (__e\d+)");
        Assert.True(cell.Success, emitted);
        Assert.Equal(2, emitted.Split($"({cell.Groups[1].Value} || (({cell.Groups[2].Value} = a.Items) is var _ && ({cell.Groups[1].Value} = true)))").Length - 1);
        Assert.Equal(3, emitted.Split("a.Items").Length - 1);

        PropertyPattern listing(long value)
        {
            var listed = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(Equal(value), IsSlice: false, slots.Int)], span);
            return Of(holder, (held, Members((count, 1))), (items, listed));
        }
    }

    [Fact]
    public void AConjunctionBindsFromTheRefStructMemberItTested()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (view, held) = RefStruct("View");
        var size = Computed(view, "Size", slots.Int);
        var (holder, _) = RefStruct("Holder");
        var inner = Computed(holder, "Inner", view);
        var bound = new CatchAllPattern(HandBuiltModel.Node(), slots.Int, new LocalVariable("s", slots.Int));
        var both = new ConjunctionPattern(HandBuiltModel.Node(), holder,
            [Of(holder, (inner, Of(view, (held, Members((count, 1)))))), Of(holder, (inner, Of(view, (size, bound))))]);

        var emitted = ValueRouteProbes.Emit(ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(holder, "a"), both));

        var cell = Regex.Match(emitted, @"\(false \? a\.Inner : default\(View\)!\) is var (__e\d+)");
        Assert.True(cell.Success, emitted);
        Assert.Equal(2, emitted.Split($"{cell.Groups[1].Value} = a.Inner").Length - 1);
        Assert.Contains($" = {cell.Groups[1].Value}.Size : ", emitted, StringComparison.Ordinal);
        Assert.Equal(3, emitted.Split("a.Inner").Length - 1);
    }

    [Fact]
    public void AnArmAfterAGuardThatWaitsDoesNotReadARefStructInsideAnother()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (view, held) = RefStruct("View");
        var (holder, _) = RefStruct("Holder");
        var inner = Computed(holder, "Inner", view);

        var emitted = ValueRouteProbes.Emit(new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "a"),
            [arm(holding(1), Waits(), 0), arm(holding(2), null, 1), arm(new CatchAllPattern(HandBuiltModel.Node(), holder, null), null, 2)], slots.Int));

        var copy = CopyOf("a", emitted);
        var cell = Regex.Match(emitted, $@"\(false \? {copy}\.Inner : default\(View\)!\) is var (__e\d+)");
        Assert.True(cell.Success, emitted);
        var waits = emitted.IndexOf("await ", StringComparison.Ordinal);
        Assert.Contains($" = {cell.Groups[1].Value}.Held", emitted[..waits], StringComparison.Ordinal);
        Assert.DoesNotContain($"{copy}.Inner", emitted[waits..], StringComparison.Ordinal);
        Assert.DoesNotMatch($@"\b{cell.Groups[1].Value}\b", emitted[waits..]);

        SwitchArm arm(Pattern pattern, Expression? guard, long result)
        {
            return new SwitchArm(HandBuiltModel.Node(), pattern, guard, HandBuiltModel.Literal(slots.Int, result));
        }

        PropertyPattern holding(long value)
        {
            return Of(holder, (inner, Of(view, (held, Members((count, value))))));
        }
    }

    [Fact]
    public void AnArmBindsAStructMemberAsEarlierGettersLeftIt()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var part = HandBuiltModel.Struct("Part");
        var held = Computed(part, "Held", At(1));
        var size = Computed(part, "Size", slots.Int);
        var holder = HandBuiltModel.Class("Holder");
        var inner = Computed(holder, "Inner", part);
        var bound = new CatchAllPattern(HandBuiltModel.Node(), part, new LocalVariable("p", part));

        var emitted = Chosen(holder, Of(holder, (inner, Of(part, (held, Members((count, 1))), (size, Equal(2))))), Of(holder, (inner, bound)));

        var cell = Assert.Single(Regex.Matches(emitted, @"default\(Part\)! is var (__e\d+)")).Groups[1].Value;
        Assert.Contains($" = {cell}.Size : ", emitted, StringComparison.Ordinal);
        Assert.Contains($"({cell} is var p)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnArmTestedAloneRunsGettersOnTheRefStructItself()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var (holder, held) = RefStruct("Holder");
        var size = Computed(holder, "Size", slots.Int);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), holder, [sized(2), sized(3)]);
        var arm = new SwitchArm(HandBuiltModel.Node(), either, null, HandBuiltModel.Literal(slots.Int, 0L));
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "a"), [arm], slots.Int);
        var (writer, diagnostics) = (new CSharpWriter(), new DiagnosticBag());

        BodyEmitter.EmitArmTest(arm, choice, new BodyEmitter.PatternStorage("held"), writer, diagnostics, guardLead: " && ");

        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"^var _ && default\(bool\) is var ", emitted);
        Assert.Equal(2, emitted.Split(" = held.Size : ").Length - 1);
        Assert.Equal(2, emitted.Split("held.Size").Length - 1);

        PropertyPattern sized(long value)
        {
            return Of(holder, (held, Members((count, 1))), (size, Equal(value)));
        }
    }

    [Fact]
    public void ADiscardedMemberIsNotRead()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();

        Assert.Equal("a is { }", Tested(Members(new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null))));
    }

    private (StructType Type, Property Held) RefStruct(string name)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { IsRef = true };
        return (type, Computed(type, "Held", At(1)));
    }

    private (StructType Type, Func<long, Pattern> Sized) Counted(bool isRef)
    {
        var holder = HandBuiltModel.Struct("Holder");
        holder.Modifiers = new MemberModifiers { IsRef = isRef };
        var held = Computed(holder, "Held", At(1));
        var size = Computed(holder, "Size", slots.Int);
        return (holder, value => Of(holder, (held, Members((count, 1))), (size, Equal(value))));
    }

    private SwitchExpression Guarded(IMistType subject, Expression? guard, Pattern first, Pattern second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "a"),
            [arm(first, guard, 0), arm(second, null, 1), arm(new CatchAllPattern(HandBuiltModel.Node(), subject, null), null, 2)], slots.Int);

        SwitchArm arm(Pattern pattern, Expression? when, long result)
        {
            return new SwitchArm(HandBuiltModel.Node(), pattern, when, HandBuiltModel.Literal(slots.Int, result));
        }
    }

    private static string Located(IMistType subject, (Pattern Pattern, Expression? Guard)[] arms, Func<int, Expression> result)
    {
        var (writer, diagnostics) = (new CSharpWriter(), new DiagnosticBag());
        var chosen = arms.Select((arm, i) => new SwitchArm(HandBuiltModel.Node(), arm.Pattern, arm.Guard, result(i))).ToArray();
        BodyEmitter.EmitLocation(new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "a"), [.. chosen], chosen[0].Result.Type), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static string NumberOf(string emitted)
    {
        return Assert.Single(Regex.Matches(emitted, @" \} is var (__e\d+) && ")).Groups[1].Value;
    }

    private static string CopyOf(string local, string emitted)
    {
        return Assert.Single(Regex.Matches(emitted, $@"\({local} is var (__e\d+) && ")).Groups[1].Value;
    }

    private static PropertyPattern Of(ConcreteType type, params (Property Member, Pattern Tested)[] members)
    {
        return new PropertyPattern(HandBuiltModel.Node(), type, [.. members.Select(member =>
            new PropertySubpattern(HandBuiltModel.Node(), member.Member.Name, member.Tested, member.Member.Type, new PropertyResult(member.Member, type, [])))]);
    }

    private static string Shared(string receiver)
    {
        return $"(__e1 ? __e2 : (__e1 = true) ? __e2 = {receiver}[{Key}] : __e2)";
    }

    private static void AssertSharesCount(string emitted, int reads)
    {
        Assert.Contains("default(bool) is var __e1 && default(int)! is var __e2", emitted, StringComparison.Ordinal);
        Assert.Equal(reads, emitted.Split("(__e1 ? __e2 : (__e1 = true) ? __e2 = ").Length - 1);
        Assert.Equal(reads, emitted.Split($"[{Key}] : __e2)").Length - 1);
    }

    private string Chosen(IMistType subject, params Pattern[] patterns)
    {
        var arms = patterns.Append(new CatchAllPattern(HandBuiltModel.Node(), subject, null))
            .Select((pattern, i) => new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(slots.Int, (long)i)));
        return ValueRouteProbes.Emit(new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "a"), [.. arms], slots.Int));
    }

    private static InvocationExpression Waits()
    {
        var built = new HandBuiltModel();
        var (boolean, definition) = (built.Type("Boolean"), built.Type("Task<>"));
        var check = new Method("CheckAsync", new ConstructedType(definition, [boolean]), [], new MemberModifiers { IsStatic = true });
        var drop = new Method("Drop", boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        var called = new LifetimeFragments().Call(check);
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), called, "Drop", boolean), [], boolean, drop, []);
    }

    private ConstructedType At(long value)
    {
        return slots.Closed(contract, slots.Literal(value));
    }

    private IDisposable Keyed()
    {
        return ClosingProperties.Enter([Mapped(HandBuiltModel.Class("Both"), (1, "A"), (2, "B"))]);
    }

    private MemberAccessExpression Read(Property property)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(At(1), "a"), property.Name, slots.Int, member: new PropertyResult(property, contract, []));
    }

    private string Tested(Pattern pattern)
    {
        return ValueRouteProbes.Emit(ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(At(1), "a"), pattern));
    }

    private ComparisonPattern Equal(long value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, value));
    }

    private PropertyPattern Members(params (Property Member, long Value)[] members)
    {
        return new PropertyPattern(HandBuiltModel.Node(), At(1), [.. members.Select(member =>
            new PropertySubpattern(HandBuiltModel.Node(), member.Member.Name, Equal(member.Value), slots.Int, new PropertyResult(member.Member, contract, [])))]);
    }

    private PropertyPattern Members(Pattern tested)
    {
        return new PropertyPattern(HandBuiltModel.Node(), At(1),
            [new PropertySubpattern(HandBuiltModel.Node(), count.Name, tested, slots.Int, new PropertyResult(count, contract, []))]);
    }

    private ListPattern Listed(params long?[] elements)
    {
        return new ListPattern(HandBuiltModel.Node(), [.. elements.Select(value => new ListPatternElement(
            value is { } tested ? Equal(tested) : new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), IsSlice: false, slots.Int))], At(1))
        {
            Reads = new CountedIndexer(element, slots.Int, count),
            Indexer = element,
            CountMember = new PropertyResult(count, contract, []),
        };
    }

    private ConcreteType Mapped(ConcreteType type, params (long Value, string Member)[] mappings)
    {
        foreach(var (value, member) in mappings)
        {
            var source = type.PropertiesList.Find(property => property.Name == member) ?? Declare(type, member);
            type.ConformancesList.Add(new ConformanceDeclaration(type, At(value), "Probe", [new PropertyMapping(source, count, At(value))], [], HandBuiltModel.Node()));
        }

        return type;
    }

    private static Property Computed(MemberType type, string name, IMistType read)
    {
        var property = new Property(name, (MistType)read, DeclarationFragments.Public) { DeclaringType = type, Getter = new PropertyAccessor() };
        type.PropertiesList.Add(property);
        return property;
    }

    private Property Declare(MemberType type, string name)
    {
        var property = new Property(name, slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = type,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        type.PropertiesList.Add(property);
        return property;
    }

    private static string[] Answers(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        _ = AbstractDispatch.EmitDispatchers(type, [], writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim())];
    }

    private sealed class Unread : MemberSupply
    {
        public override void Supply(MemberType type, MemberParts part)
        {
        }
    }
}