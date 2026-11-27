// The single decisions a lifetime plan stands on, each called with inputs built directly.

using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
                    var substructural = discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
                    cases.Add(shape, discipline, OwnershipKind.Unrestricted, substructural);

                    if(substructural)
                    {
                        cases.Add(shape, discipline, OwnershipKind.Owned, true);
                    }
                }
            }

            foreach(var shape in new[] { "owned struct", "owned class" })
            {
                cases.Add(shape, SubstructuralDiscipline.None, OwnershipKind.Unrestricted, false);
                cases.Add(shape, SubstructuralDiscipline.None, OwnershipKind.Owned, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(TrackingCases))]
    public void OwnershipTrackingDependsOnDisciplineAndReferenceOwnership(string shape, SubstructuralDiscipline discipline, OwnershipKind ownership, bool expected)
    {
        var value = f.DisciplinedValue(shape.Replace("owned ", "", StringComparison.Ordinal), discipline);
        if(shape.StartsWith("owned ", StringComparison.Ordinal))
        {
            var definition = (ConcreteType)value;
            definition.Modifiers = definition.Modifiers with { IsOwned = true };
        }

        Assert.Equal(expected, OwnershipAnalyzer.Tracked(f.Local("value", value, ownership)));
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
    public void AnArrayGivesALinearOrAffineElementThatIsNoRefStructItsDisciplineRefusal(string shape, SubstructuralDiscipline discipline)
    {
        var element = shape == "type-parameter" ? Constrained(discipline) : f.DisciplinedValue(shape, discipline);
        var refused = discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine && shape != "ref-struct";

        var decided = OwnedTypeArguments.Element(element, ElementPosition.ArrayElement, new CloneDerivation([]));

        Assert.Equal(refused ? "MIST0458" : null, decided?.Descriptor.Number.Value);
    }

    [Fact]
    public void AnArrayGivesAnOwnedElementWithNoDisciplineTheOwnedValueRefusal()
    {
        var engine = HandBuiltModel.Class("Engine");
        engine.Modifiers = engine.Modifiers with { IsOwned = true };

        var decided = OwnedTypeArguments.Element(engine, ElementPosition.ArrayElement, new CloneDerivation([engine]));

        Assert.Equal("MIST0538", decided?.Descriptor.Number.Value);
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
        var carried = new Method("Carry", f.Void, [Tiered("t", f.Token)], default)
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

    [Fact]
    public void ALeaseOrAFieldReadOnlyViewsAValueItsHolderReleases()
    {
        Assert.True(LifetimeOwners.IsView(Ref(f.Local("v", ownership: OwnershipKind.Frozen))));
        Assert.True(LifetimeOwners.IsView(Ref(f.Local("b", ownership: OwnershipKind.Borrowed))));
        Assert.True(LifetimeOwners.IsView(Ref(Owned("p", f.Token, OwnershipKind.Frozen))));
        Assert.True(LifetimeOwners.IsView(Ref(f.First)));
        Assert.False(LifetimeOwners.IsView(Ref(f.Local("t"))));
        Assert.False(LifetimeOwners.IsView(f.New(1)));
        Assert.False(LifetimeOwners.IsView(Ref(f.Local("w", HandBuiltModel.OwnedClass("Ware"), OwnershipKind.Frozen))));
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