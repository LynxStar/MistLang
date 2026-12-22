using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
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

        var tested = Tested(either);

        Assert.Contains("default(bool) is var __e1 && default(int)! is var __e2", tested);
        Assert.Equal(2, tested.Split($"(__e1 || ((__e2 = __e3[{Key}]) is var _ && (__e1 = true)))").Length - 1);
    }

    [Fact]
    public void ArmsThatRepeatAMemberReadItOnce()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var properties = Keyed();
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(At(1), "a"),
        [
            new SwitchArm(HandBuiltModel.Node(), Members((count, 1)), null, HandBuiltModel.Literal(slots.Int, 10L)),
            new SwitchArm(HandBuiltModel.Node(), Members((count, 3)), null, HandBuiltModel.Literal(slots.Int, 30L)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), At(1), null), null, HandBuiltModel.Literal(slots.Int, 0L)),
        ], slots.Int);

        var emitted = ValueRouteProbes.Emit(choice);

        Assert.StartsWith("(a is var __e3 && default(bool) is var __e1 && default(int)! is var __e2) switch", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split($"(__e1 || ((__e2 = __e3[{Key}]) is var _ && (__e1 = true)))").Length - 1);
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
}