using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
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
/// by the member of the closing the value holds (runtime-dependent-values Requirement 11.2).
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosingPropertyEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType contract;
    private readonly TypeParameter slot;
    private readonly Property count;

    public ClosingPropertyEmissionTests()
    {
        contract = new AbstractType("IA<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        slot = new TypeParameter("N", 0, contract.Scope, contract) { IsDependent = true, Domain = (MistType)slots.Int };
        contract.TypeParametersList.Add(slot);
        TypeParameterDomainResolver.ProjectValues(contract);
        count = Declare(contract, "Count");
    }

    [Fact]
    public void EachClosingReadsAndWritesTheMemberItsMappingNames()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var both = Mapped(HandBuiltModel.Class("Both"), (1, "A"), (2, "B"));
        using var keyed = ClosingProperties.Enter(ClosingProperties.Discover([both]));

        Assert.Equal(
            [
                "int Probe.IA.this[Probe.IA.\u01C0Count \u01C0key, int __N]", "{",
                "get", "{", "if(__N == 1) { return this.A; }", "return this.B;", "}",
                "set", "{", "if(__N == 1) { this.A = value; return; }", "this.B = value;", "}", "}",
                "int Probe.IA.this[Probe.IA.\u01C0Count \u01C0key, System.Func<int, bool> __admits]", "{",
                "get", "{", "if(__admits(1)) { return this.A; }", "return this.B;", "}",
                "set", "{", "if(__admits(1)) { this.A = value; return; }", "this.B = value;", "}", "}",
            ],
            Answers(both));
    }

    [Fact]
    public void AStructAlsoAnswersItsOwnDefaultsWithoutBoxing()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var both = Mapped(HandBuiltModel.Struct("Both"), (1, "A"), (2, "B"));
        using var keyed = ClosingProperties.Enter(ClosingProperties.Discover([both]));

        Assert.Contains("private int this[Probe.IA.\u01C0Count \u01C0key, int __N]", Answers(both));
    }

    [Fact]
    public void AClosingNoMappingNamesKeepsTheTypesOwnMember()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var both = Mapped(HandBuiltModel.Class("Both"), (2, "B"));
        both.BaseAbstractTypes.Add(slots.Closed(contract, slots.Literal(1)));
        var own = Declare(both, "Count");

        Assert.Same(own, ClosingProperties.Answer(both, slots.Closed(contract, slots.Literal(1)), count).Member);
        Assert.Equal("B", ClosingProperties.Answer(both, slots.Closed(contract, slots.Literal(2)), count).Member?.Name);
        Assert.Same(count, Assert.Single(ClosingProperties.Discover([both])));
    }

    [Fact]
    public void AnInheritedMappingStillAnswersTheClosingItsBaseNames()
    {
        using var routes = SlotRoutes.Enter([slot]);
        var parent = Mapped(HandBuiltModel.Class("Parent"), (1, "A"));
        var child = Mapped(HandBuiltModel.Class("Child", parent), (2, "B"));

        Assert.Equal("A", ClosingProperties.Answer(child, slots.Closed(contract, slots.Literal(1)), count).Member?.Name);
        Assert.Equal("B", ClosingProperties.Answer(child, slots.Closed(contract, slots.Literal(2)), count).Member?.Name);
    }

    [Fact]
    public void APropertyWithOneAnswerOrAnAbstractClosedOnlyByLiteralsStaysAPlainProperty()
    {
        var one = Mapped(HandBuiltModel.Class("One"), (1, "A"), (2, "A"));
        var two = Mapped(HandBuiltModel.Class("Two"), (1, "A"), (2, "B"));

        Assert.Empty(ClosingProperties.Discover([two]));

        using var routes = SlotRoutes.Enter([slot]);
        using var keyed = ClosingProperties.Enter(ClosingProperties.Discover([one]));

        Assert.False(ClosingProperties.IsKeyed(count));
        Assert.Empty(Answers(one));
        Assert.Equal("a.Count", ValueRouteProbes.Emit(Read(slots.Literal(1))));
    }

    [Fact]
    public void AReadPassesTheValueOfALiteralClosingAndThePredicateOfAnyOther()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var keyed = ClosingProperties.Enter([count]);

        Assert.Equal("a[default(Probe.IA.\u01C0Count), 1]", ValueRouteProbes.Emit(Read(slots.Literal(1))));
        Assert.Equal("a[default(Probe.IA.\u01C0Count), __vN => true]", ValueRouteProbes.Emit(Read(UnknownType.Instance)));
    }

    [Fact]
    public void APropertyPatternReadsTheClosingsMemberBesideThePattern()
    {
        using var routes = SlotRoutes.Enter([slot]);
        using var keyed = ClosingProperties.Enter([count]);
        var held = slots.Closed(contract, slots.Literal(2));
        var five = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 5L));
        var property = new PropertyPattern(HandBuiltModel.Node(), held, [new PropertySubpattern(HandBuiltModel.Node(), "Count", five, slots.Int, new PropertyResult(count, contract, []))]);
        BodyEmitter.ResetTemporaries();

        var emitted = ValueRouteProbes.Emit(ValueRouteProbes.Is(slots, HandBuiltRefinements.Local(held, "a"), property));

        Assert.Matches(@"^\(a is \{ \} (\w+) && \(\1\[default\(Probe\.IA\.\u01C0Count\), 2\] is 5\)\)$", emitted);
    }

    private MemberAccessExpression Read(IMistType argument)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(contract, argument), "a"), "Count", slots.Int, member: new PropertyResult(count, contract, []));
    }

    private ConcreteType Mapped(ConcreteType type, params (long Value, string Member)[] mappings)
    {
        foreach(var (value, member) in mappings)
        {
            var closing = slots.Closed(contract, slots.Literal(value));
            var source = type.PropertiesList.Find(property => property.Name == member) ?? Declare(type, member);
            type.ConformancesList.Add(new ConformanceDeclaration(type, closing, "Probe", [new PropertyMapping(source, count, closing)], [], HandBuiltModel.Node()));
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
        _ = ClosingPropertyEmitter.EmitAnswers(type, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim())];
    }
}