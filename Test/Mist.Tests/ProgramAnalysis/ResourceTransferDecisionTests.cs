// The single decisions a lifetime plan stands on, each called with inputs built directly.

using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ResourceTransferDecisionTests
{
    private readonly LifetimeFragments f = new();

    public static TheoryData<string, SubstructuralDiscipline, OwnershipKind, bool> TrackingCases
    {
        get
        {
            var cases = new TheoryData<string, SubstructuralDiscipline, OwnershipKind, bool>();
            foreach(var shape in new[] { "struct", "ref-struct", "constructed-struct", "class" })
            {
                foreach(var discipline in Enum.GetValues<SubstructuralDiscipline>())
                {
                    foreach(var ownership in new[] { OwnershipKind.Unrestricted, OwnershipKind.Owned })
                    {
                        cases.Add(shape, discipline, ownership,
                            discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine
                            || (shape == "class" && ownership == OwnershipKind.Owned));
                    }
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(TrackingCases))]
    public void OwnershipTrackingDependsOnDisciplineAndReferenceOwnership(string shape, SubstructuralDiscipline discipline, OwnershipKind ownership, bool expected)
    {
        Assert.Equal(expected, OwnershipAnalyzer.Tracked(f.Local("value", f.DisciplinedValue(shape, discipline), ownership)));
    }

    public static TheoryData<string, SubstructuralDiscipline> ArrayElementCases
    {
        get
        {
            var cases = new TheoryData<string, SubstructuralDiscipline>();
            foreach(var shape in new[] { "struct", "ref-struct", "constructed-struct", "class", "type-parameter" })
            {
                foreach(var discipline in Enum.GetValues<SubstructuralDiscipline>())
                {
                    cases.Add(shape, discipline);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ArrayElementCases))]
    public void AnArrayRefusesOnlyLinearAndAffineElementsThatAreNotRefStructs(string shape, SubstructuralDiscipline discipline)
    {
        var element = shape == "type-parameter" ? Constrained(discipline) : f.DisciplinedValue(shape, discipline);
        var refused = discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine && shape != "ref-struct";

        Assert.Equal(refused ? discipline : null, DisciplineAnalyzer.ArrayRefuses(element));
    }

    [Fact]
    public void OnlyACallThatCanFailToBeginLeavesItsArgumentsWithTheCaller()
    {
        var box = Ref(new LocalVariable("b", f.Box));

        Assert.Equal(CallEntry.Conditional, CallEntries.Of(f.CallOn(box, conditional: true), _ => false));
        Assert.Equal(CallEntry.Absentable, CallEntries.Of(f.CallOn(box, conditional: false), _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(box, conditional: false), _ => true));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(new ThisExpression(HandBuiltModel.Node(), f.Box), conditional: false), _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.Call(f.Take), _ => false));
    }

    [Fact]
    public void ACallOnAFreshValueALiteralATypeAnExtensionCarrierOrAValueTypeAlwaysEnters()
    {
        var fresh = new NewExpression(HandBuiltModel.Node(), f.Box, [], null, [], null);
        var literal = HandBuiltModel.Literal(f.Model.Type("String"), "text");
        var type = new TypeReferenceExpression(HandBuiltModel.Node(), f.Box);
        var lease = Ref(new LocalVariable("l", f.Lease));
        var contract = Ref(new LocalVariable("c", new AbstractType("IBox", "Probe", new Scope(null), null, null)));
        var carried = new Method("Carry", f.Void, [new Parameter("t", f.Token)], default)
        {
            DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null),
        };
        var carrierCall = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("b", f.Box)), carried.Name, f.Void), [], f.Void, carried, [f.Token]);

        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(fresh, conditional: false), _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(literal, conditional: false), _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(type, conditional: false), _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(carrierCall, _ => false));
        Assert.Equal(CallEntry.Certain, CallEntries.Of(f.CallOn(lease, conditional: false), _ => false));
        Assert.Equal(CallEntry.Absentable, CallEntries.Of(f.CallOn(contract, conditional: false), _ => false));
    }

    [Fact]
    public void OnlyAFreshValuePassedToAFrozenOrBorrowedParameterIsLent()
    {
        var borrowed = new Method("Borrow", f.Void, [Owned("t", f.Token, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var fresh = f.New(1);
        var made = f.Call(f.Make);

        Assert.Equal([fresh], LentValues.Of(f.Call(f.Peek, fresh)).Select(lent => lent.Value));
        Assert.Equal([made], LentValues.Of(f.Call(borrowed, made)).Select(lent => lent.Value));
        Assert.Empty(LentValues.Of(f.Call(f.Peek, Ref(f.Local("t")))));
        Assert.Empty(LentValues.Of(f.Call(f.Take, f.New(2))));
        Assert.Empty(LentValues.Of(f.Call(f.Lend, f.New(3))));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void TheFreshArmOfASelectionPassedToAFrozenParameterIsLent(string selection)
    {
        var made = f.Call(f.Make);

        Assert.Equal([made], LentValues.Of(f.Call(f.Peek, f.Selected(selection, Ref(f.Local("t")), made))).Select(lent => lent.Value));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheResultOfAUserDeclaredConversionPassedByLocationIsLentAndAClonesCopyIsNot(bool copiesClone, bool lent)
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var borrow = new Method("Borrow", f.Void, [Owned("t", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var conversion = new CastOperator(type, new Parameter("n", f.Int32), false, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = (ConcreteType)type,
            CopiesClone = copiesClone,
        };
        var converted = new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 6L), type,
            [new ConversionFunction(conversion, f.Int32, type)], type);

        Assert.Equal(lent ? [converted] : [], LentValues.Of(f.Call(borrow, converted)).Select(found => found.Value));
    }

    [Fact]
    public void ByLocationBorrowHoldsOnlyTheExchangeTemporaryOfTheLentSelection()
    {
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var node = HandBuiltModel.Node();
        var borrow = new Method("Borrow", f.Void, [Owned("t", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var storage = new Method("Storage", type, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var exchange = new ReplaceExpression(node, Ref(new LocalVariable("slot", type)), new NewExpression(node, type, [], null, [], []), type);
        var selection = f.Selected("switch", f.Call(storage), exchange);

        Assert.Same(exchange, Assert.Single(LentValues.Of(f.Call(borrow, selection))).Value);
    }

    /// <summary>
    /// Extracting a Result keeps its active payload's cleanup obligation (specs/exceptions design), and
    /// propagation transfers ownership as the matching early return would (exceptions Requirement 3.4). So the
    /// statement holds a fresh Result it propagates or inspects, exactly once. A named Result stays with its
    /// local, and one with nothing to release is not held.
    /// </summary>
    [Fact]
    public void AFreshResultCarrierIsHeldOnceByTheStatementThatPropagatesOrInspectsIt()
    {
        var shapes = new ResultModel();
        var carrying = shapes.Result(f.Token, shapes.Text);
        var plain = shapes.Result(shapes.Integer, shapes.Text);
        Method maker(IMistType type)
        {
            return new Method("Made", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        }

        var propagated = f.Call(maker(carrying));
        var inspected = f.Call(maker(carrying));
        var named = new LocalVariable("r", carrying);

        Assert.Same(propagated, Assert.Single(LentValues.Once(Declare(f.Local("v"), shapes.Propagate(propagated, plain)))));
        Assert.Same(inspected, Assert.Single(LentValues.Once(Run(shapes.Inspect(inspected)))));
        Assert.Empty(LentValues.Once(Declare(f.Local("w"), shapes.Propagate(Ref(named), plain))));
        Assert.Empty(LentValues.Once(Declare(f.Local("n", shapes.Integer), shapes.Propagate(f.Call(maker(plain)), plain))));
    }

    [Fact]
    public void ALeaseOrAFieldReadOnlyViewsAValueItsHolderReleases()
    {
        Assert.True(LifetimeOwners.IsView(Ref(f.Local("v", ownership: OwnershipKind.Frozen))));
        Assert.True(LifetimeOwners.IsView(Ref(f.Local("b", ownership: OwnershipKind.Borrowed))));
        Assert.True(LifetimeOwners.IsView(Ref(Owned("p", f.Token, OwnershipKind.Frozen))));
        Assert.True(LifetimeOwners.IsView(Ref(f.First)));
        Assert.False(LifetimeOwners.IsView(Ref(f.Local("t"))));
        Assert.False(LifetimeOwners.IsView(f.New(1)));
        Assert.False(LifetimeOwners.IsView(Ref(f.Local("s", f.Shared, OwnershipKind.Frozen))));
    }

    [Fact]
    public void ALinearRefStructIsTrackedLikeAnyLinearValue()
    {
        Assert.True(LocalLifetimes.IsTracked(f.Lease));
    }

    /// <summary>
    /// A linear type with no Drop and no droppable field has nothing a release could call.
    /// </summary>
    [Fact]
    public void ALinearTypeWithNothingToReleaseIsNotTracked()
    {
        var ticket = HandBuiltModel.Class("Ticket");
        ticket.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        ticket.FieldsList.Add(new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = ticket });

        Assert.False(LocalLifetimes.IsTracked(ticket));
        Assert.True(LocalLifetimes.IsTracked(f.Holder));
    }

    private static TypeParameter Constrained(SubstructuralDiscipline discipline)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        TypeParameterConstraintKind? kind = discipline switch
        {
            SubstructuralDiscipline.Linear => TypeParameterConstraintKind.Linear,
            SubstructuralDiscipline.Affine => TypeParameterConstraintKind.Affine,
            SubstructuralDiscipline.Relevant => TypeParameterConstraintKind.Relevant,
            _ => null,
        };

        if(kind is { } constraint)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        return parameter;
    }
}