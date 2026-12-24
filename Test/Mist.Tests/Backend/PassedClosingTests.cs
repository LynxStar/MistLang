using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

public sealed class PassedClosingTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly StructType cell;
    private readonly StructType sibling;
    private readonly Method same;
    private readonly TypeParameter x = new("X", 0, new Scope(null), null);

    public PassedClosingTests()
    {
        ring = Ring(slots, out capacity);
        cell = Nested("Cell");
        sibling = Nested("Sibling");
        same = new Method("Same", slots.Refinements.Bool, [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null), DeclaringType = ring };
        same.TypeParametersList.Add(x);
        x.DeclaringMethod = same;
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("none", false)]
    [InlineData("this", false)]
    [InlineData("bare type", false)]
    [InlineData("own closing", false)]
    [InlineData("literal closing", true)]
    [InlineData("value of a literal closing", true)]
    [InlineData("value of an unknown closing", true)]
    [InlineData("value of a type derived from its own closing", false)]
    [InlineData("value of a type derived from a literal closing", true)]
    public void ACallHandsTheCopyAnotherSlotOnlyThroughAnotherClosing(string receiver, bool apart)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var four = slots.Closed(ring, slots.Literal(4));
        Expression? called = receiver switch
        {
            "none" => null,
            "this" => new ThisExpression(HandBuiltModel.Node(), ring),
            "bare type" => new TypeReferenceExpression(HandBuiltModel.Node(), ring),
            "own closing" => new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(ring, capacity)),
            "literal closing" => new TypeReferenceExpression(HandBuiltModel.Node(), four),
            "value of a literal closing" => HandBuiltRefinements.Local(four, "b"),
            "value of an unknown closing" => HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "b"),
            "value of a type derived from its own closing" => HandBuiltRefinements.Local(Derived(slots.Closed(ring, capacity)), "b"),
            _ => HandBuiltRefinements.Local(Derived(four), "b"),
        };

        Assert.Equal(apart ? [capacity] : [], PassedClosings.Apart(same, called, ring));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACopyThatPassesItsParameterOnPassesTheDifferenceOn()
    {
        var inner = new TypeParameter("Y", 0, new Scope(null), null);
        var unrelated = new TypeParameter("Z", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);
        using var passed = PassedClosings.Enter(
            [new(inner, new TupleType([x, slots.Int]), []), new(x, cell, [capacity]), new(unrelated, cell, [])], [(x, cell)]);

        Assert.Equal([capacity], PassedClosings.Foreign(x, cell));
        Assert.Equal([capacity], PassedClosings.Foreign(inner, cell));
        Assert.Empty(PassedClosings.Foreign(unrelated, cell));
        Assert.Empty(PassedClosings.Foreign(x, sibling));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ATestAgainstThePassedTypeIsRefusedWhereItsSlotIsNotTheCopysOwn(bool apart, bool generic)
    {
        IMistType argument = cell;
        if(generic)
        {
            cell.TypeParametersList.Add(new TypeParameter("U", 0, cell.Scope, cell));
            argument = slots.Closed(cell, slots.Int);
        }

        using var routes = SlotRoutes.Enter([capacity]);
        using var passed = PassedClosings.Enter([new(x, argument, apart ? [capacity] : [])], [(x, argument)]);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, new BodyTypeTypeDeclarationNode());
        using var copy = TypeEmitter.Specializing(same, [argument]);
        var subject = HandBuiltRefinements.Local(UnknownType.Instance, "o");

        Assert.Contains("__Capacity == __Capacity", Emit(Is(slots, subject, Tested(argument, null))), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());

        var test = new CSharpWriter();
        BodyEmitter.EmitExpression(Is(slots, subject, Tested(x, null)), test, diagnostics);

        Assert.Contains($"__Capacity == {(apart ? "default" : "__Capacity")}", test.ToString(), StringComparison.Ordinal);
        Assert.Equal(apart ? ["MIST0499"] : [], diagnostics.ToImmutableArray().Select(refused => refused.Number.Value));
    }

    private static ClassType Derived(ConstructedType from)
    {
        var derived = HandBuiltModel.Class("Sub");
        derived.BaseType = from;
        return derived;
    }

    private StructType Nested(string name)
    {
        var nested = new StructType(name, "Probe", new Scope(ring.Scope), ring, new BodyTypeTypeDeclarationNode());
        ring.NestedTypes.Add(nested);
        return nested;
    }
}