using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A type that reaches one abstract at two values, each through a parent whose default calls the abstract's slot
/// (explicit-closing-implementations Requirement 8.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class RestatedDefaultClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private AbstractType sized = null!;
    private Method size = null!;
    private AbstractType atTwo = null!;
    private AbstractType atOne = null!;

    public RestatedDefaultClosingEmissionTests()
    {
        Declare(defaulted: true);
    }

    private void Declare(bool defaulted)
    {
        sized = (AbstractType)HandBuiltSlots.Generic(Abstract("ISized<>"), "N", slots.Int);
        TypeParameterDomainResolver.ProjectValues(sized);
        size = Method(sized, "Size", defaulted ? new LiteralBody(0L) : null);
        atTwo = Abstract("IAtTwo");
        atTwo.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(2)));
        _ = Method(atTwo, "Twice", new CallBody(size));
        atOne = Abstract("IAtOne");
        atOne.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(1)));
        _ = Method(atOne, "Thrice", new CallBody(size));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EachRestatedDefaultPassesTheValueOfTheClosingItWasReachedThrough(bool structure, bool reversed)
    {
        var lines = Routed(Conformer(structure, reversed));

        Assert.Equal("return ((Probe.ISized)this).Size(2);", Returned(lines, "Twice"));
        Assert.Equal("return ((Probe.ISized)this).Size(1);", Returned(lines, "Thrice"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1, 2)]
    public void AMethodGroupOfASlotAClassAnswersWithItsOwnMemberPassesTheValueOfTheClosing(params int[] answered)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var tick = Method(sized, "Tick", new LiteralBody(0L), new Parameter("v", slots.Closed(ring, sized.TypeParametersList[0])));
        _ = Method(atTwo, "TwiceGroup", new GroupBody(tick, atTwo, slots.Closed(ring, slots.Literal(2))));
        _ = Method(atOne, "ThriceGroup", new GroupBody(tick, atOne, slots.Closed(ring, slots.Literal(1))));
        var conformer = Conformer(structure: false, reversed: false);
        foreach(var value in answered)
        {
            _ = Method(conformer, "Tick", new LiteralBody(1L), new Parameter("v", slots.Closed(ring, slots.Literal(value))));
        }

        var lines = Routed(conformer, ring);

        Assert.Contains("__receiver.Tick(2, __arg0)", Returned(lines, "TwiceGroup"), StringComparison.Ordinal);
        Assert.Contains("__receiver.Tick(1, __arg0)", Returned(lines, "ThriceGroup"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "return ((Probe.ISized)this).Size(2);")]
    [InlineData(false, "return Size();")]
    public void AClassWhoseOwnMemberFitsEveryClosingStillDispatchesTheOneAWithBlockMaps(bool defaulted, string twice)
    {
        Declare(defaulted);
        var conformer = Conformer(structure: false, reversed: false);
        MapPrevAtOneBesideAnOwnSize(conformer);

        var lines = Routed(conformer);

        Assert.Equal(twice, Returned(lines, "Twice"));
        Assert.Equal("return ((Probe.ISized)this).Size(1);", Returned(lines, "Thrice"));
    }

    [Fact]
    public void AStructCallsItsOwnMemberAtOneClosingAndTheMappedMembersRelayAtTheOther()
    {
        var conformer = Conformer(structure: true, reversed: false);
        MapPrevAtOneBesideAnOwnSize(conformer);

        var lines = Routed(conformer);

        Assert.Equal("return Size();", Returned(lines, "Twice"));
        Assert.Matches(@"^return __conformance\w+\(1\);$", Returned(lines, "Thrice"));
    }

    [Fact]
    public void AStructsMappedMemberIsReachedPastAnOwnMemberWhereTheAbstractIsNotValueRouted()
    {
        var conformer = Conformer(structure: true, reversed: false);
        MapPrevAtOneBesideAnOwnSize(conformer);

        var lines = TypeBody(conformer);

        Assert.Equal("return Size();", Returned(lines, "Twice"));
        Assert.Matches(@"^return __conformance\w+\(\);$", Returned(lines, "Thrice"));
    }

    [Theory]
    [InlineData(false, "return ((Probe.ISized)this).Size(1);")]
    [InlineData(true, "return Size();")]
    public void AtItsOnlyClosingAClassDispatchesAndAStructCallsItsOwnMemberBesideAMapping(bool structure, string call)
    {
        var conformer = Conformer(structure, reversed: false);
        _ = conformer.BaseAbstractTypes.Remove(atTwo);
        MapPrevAtOneBesideAnOwnSize(conformer);

        Assert.Equal(call, Returned(Routed(conformer), "Thrice"));
    }

    [Fact]
    public void ACallOnAnotherValueOfTheStructIsNotSentToTheMappedMembersRelay()
    {
        var conformer = Conformer(structure: true, reversed: false);
        MapPrevAtOneBesideAnOwnSize(conformer);
        var other = new Parameter("d", conformer);
        _ = Method(atOne, "Of", new CallBody(size, other), other);

        Assert.Equal("return d.Size();", Returned(Routed(conformer), "Of"));
        Assert.Equal("return d.Size();", Returned(TypeBody(conformer), "Of"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallOnAnotherTypePassesTheValueOfThatTypesClosing(bool structure)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var tick = Method(sized, "Tick", new LiteralBody(0L), new Parameter("v", slots.Closed(ring, sized.TypeParametersList[0])));
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = Public();
        holder.BaseAbstractTypes.AddRange([slots.Closed(sized, slots.Literal(2)), slots.Closed(sized, slots.Literal(1))]);
        _ = Method(holder, "Tick", new LiteralBody(1L), new Parameter("v", slots.Closed(ring, slots.Literal(1))));
        var other = new Parameter("d", holder);
        var atTwoRing = new Parameter("v", slots.Closed(ring, slots.Literal(2)));
        _ = Method(atOne, "Use", new CallBody(tick, other, atTwoRing) { DefaultClosing = slots.Closed(sized, slots.Literal(2)) }, other, atTwoRing);

        Assert.Equal("return ((Probe.ISized)d).Tick(2, v);", Returned(Routed(Conformer(structure, reversed: false), ring), "Use"));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void ACallOrGroupOnAnotherValuePassesTheValueOfTheClosingItSelected(int selected, bool reversed)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        var tick = Method(sized, "Tick", new LiteralBody(0L), new Parameter("v", slots.Closed(ring, sized.TypeParametersList[0])));
        var other = new Parameter("d", Conformer(structure: false, reversed));
        var argument = new Parameter("v", slots.Closed(ring, slots.Literal(selected)));
        var closing = slots.Closed(sized, slots.Literal(selected));
        _ = Method(atOne, "Use", new CallBody(tick, other, argument) { DefaultClosing = closing }, other, argument);
        _ = Method(atOne, "UseGroup", new GroupBody(tick, atOne, argument.Type) { On = other, DefaultClosing = closing }, other);

        var lines = Routed(Conformer(structure: false, reversed: false), ring);

        Assert.Equal($"return ((Probe.ISized)d).Tick({selected}, v);", Returned(lines, "Use"));
        Assert.Contains($".Tick({selected}, __arg0)", Returned(lines, "UseGroup"), StringComparison.Ordinal);
    }

    private ConcreteType Conformer(bool structure, bool reversed)
    {
        ConcreteType conformer = structure ? HandBuiltModel.Struct("Conformer") : HandBuiltModel.Class("Conformer");
        conformer.Modifiers = Public();
        conformer.BaseAbstractTypes.AddRange(reversed ? [atOne, atTwo] : [atTwo, atOne]);
        return conformer;
    }

    private void MapPrevAtOneBesideAnOwnSize(ConcreteType conformer)
    {
        _ = Method(conformer, "Size", new LiteralBody(7L));
        var prev = Method(conformer, "Prev", new LiteralBody(1L));
        var closing = slots.Closed(sized, slots.Literal(1));
        conformer.ConformancesList.Add(new ConformanceDeclaration(conformer, closing, "Probe", [new MethodMapping(prev, size, closing)], [], HandBuiltModel.Node()));
    }

    private Method Method(MemberType owner, string name, MethodBody? body, params Parameter[] parameters)
    {
        Expression? returned = body switch
        {
            CallBody { Callee: var callee, On: var on, Arguments: var arguments, DefaultClosing: var closing } => new InvocationExpression(
                HandBuiltModel.Node(),
                on is null
                    ? new MethodReferenceExpression(HandBuiltModel.Node(), callee, [])
                    : new MemberAccessExpression(HandBuiltModel.Node(), Read(on), callee.Name, slots.Int, member: new MethodGroupResult([callee])),
                [.. arguments.Select(Read)], slots.Int, callee, [.. arguments.Select(argument => argument.Type)])
            {
                DefaultClosing = closing
            },
            GroupBody { Slot: var slot, Self: var self, Argument: var argument, On: var on, DefaultClosing: var closing } => new FunctionReferenceExpression(
                HandBuiltModel.Node(), on is null ? new ThisExpression(HandBuiltModel.Node(), self) : Read(on), slot, new FunctionType([argument], slots.Int))
            {
                DefaultClosing = closing
            },
            LiteralBody { Value: var value } => HandBuiltModel.Literal(slots.Int, value),
            _ => null,
        };
        var type = returned?.Type ?? slots.Int;
        var method = new Method(name, type, [.. parameters], Public())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = returned is null ? null : HandBuiltModel.Block(new ReturnStatement(returned, type)),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static LocalReferenceExpression Read(Parameter parameter)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter });
    }

    private List<string> Routed(ConcreteType conformer, params MemberType[] alsoRouted)
    {
        using var routes = SlotRoutes.Enter([.. alsoRouted.Prepend(sized).Select(type => type.TypeParametersList[0])]);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        return TypeBody(conformer);
    }

    private List<string> TypeBody(ConcreteType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var model = slots.Refinements.Built.Model;
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private static string Returned(List<string> lines, string method)
    {
        var declared = Assert.Single(Enumerable.Range(0, lines.Count), index => lines[index].StartsWith("public ", StringComparison.Ordinal) && lines[index].Contains($" {method}(", StringComparison.Ordinal));
        return lines[declared + 2];
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = Public() };
    }

    private static MemberModifiers Public()
    {
        return new MemberModifiers { Accessibility = Accessibility.Public };
    }

    private abstract record MethodBody;

    private sealed record LiteralBody(long Value) : MethodBody;

    private sealed record GroupBody(Method Slot, AbstractType Self, IMistType Argument) : MethodBody
    {
        public Parameter? On { get; init; }

        public ConstructedType? DefaultClosing { get; init; }
    }

    private sealed record CallBody(Method Callee, Parameter? On = null, params Parameter[] Arguments) : MethodBody
    {
        public ConstructedType? DefaultClosing { get; init; }
    }
}