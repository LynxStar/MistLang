using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
/// A closing that holds <c>unknown</c>, from the route decision to what is emitted (runtime-dependent-values
/// design, <em>Two routes</em>): its declaration is value-routed where the closing is read through for a slot
/// or tested against, so the test names the class rather than <c>dynamic</c>, and a closing that is only
/// passed leaves the declaration on the carrier route.
/// </summary>
[Trait("Tier", "2")]
public sealed class PartlyUnknownClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType pair;
    private readonly ClassType ring;

    public PartlyUnknownClosingEmissionTests()
    {
        pair = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("P<,>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("R<>"), "Capacity", slots.Int);

        foreach(var type in new[] { pair, ring })
        {
            type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
            TypeParameterDomainResolver.ProjectValues(type);
        }
    }

    private IDisposable Routed(IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<TypeParameter> reads)
    {
        return SlotRoutes.Enter(SlotRoutes.Discover(closings, reads, [pair, ring]));
    }

    [Fact]
    public void ATestAgainstAClosingOfUnknownsNamesTheClassSoAnotherClassesValueFailsIt()
    {
        var unknowns = slots.Closed(pair, UnknownType.Instance, UnknownType.Instance);
        var test = new TypeTestPattern(HandBuiltModel.Node(), unknowns, null);
        using var routes = Routed([(pair, unknowns.TypeArguments)], SlotRoutes.Unspelled(test));

        Assert.Equal("x is Probe.P", PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), test, slots.Refinements.Bool)));
    }

    [Fact]
    public void ASlotReadThroughAClosingThatHoldsUnknownInAnotherSlotIsTheValuesField()
    {
        var b = pair.TypeParametersList[1];
        var closing = slots.Closed(pair, UnknownType.Instance, slots.Literal(3));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing, "p"), b.Name, slots.Int, member: new TypeResult(b));
        using var routes = Routed([(pair, closing.TypeArguments)], [SlotRoutes.ReadThroughUnknown(read)!]);

        Assert.Equal("p.__B", PropertyPatternEmissionTests.Emit(read));
    }

    [Fact]
    public void OverloadsOverTwoLiteralClosingsStayDistinctWhereAClosingOfUnknownIsOnlyPassed()
    {
        var program = new ClassType("Program", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var three = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(3)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var four = new Method("Name", slots.Int, [new Parameter("r", slots.Closed(ring, slots.Literal(4)))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var passed = new Method("Pass", slots.Int, [new Parameter("r", slots.Closed(ring, UnknownType.Instance))], default) { DeclaringType = program, Scope = program.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        program.MethodsList.AddRange([three, four, passed]);
        using var routes = Routed([(ring, [slots.Literal(3)]), (ring, [slots.Literal(4)]), (ring, [UnknownType.Instance])], []);
        var diagnostics = new DiagnosticBag();

        ValueRouteEmitter.Report(program, diagnostics);

        Assert.False(SlotRoutes.IsValueRouted(ring.TypeParametersList[0]));
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}