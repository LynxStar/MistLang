using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which type parameters take a witness for the lengths of the arrays that fill them, because two closings of one C# type
/// share its static storage (generics-type-arguments Requirement 10 with runtime-dependent-values Requirement 10.1).
/// </summary>
[Trait("Tier", "1")]
public sealed class LengthClosingDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly TypeParameter t;

    public LengthClosingDecisionTests()
    {
        t = Counted(box, "T");
    }

    [Fact]
    public void TwoLengthsOfOneCSharpTypeSplitTheStaticsOfTheTypeTheyFill()
    {
        Assert.Equal([t], Sized([(box, [Of(3)]), (box, [Of(5)])]));
    }

    [Fact]
    public void OneLengthOrTwoCSharpTypesSplitNothing()
    {
        var text = slots.Closed(slots.Array, slots.Refinements.Built.Type("String"), slots.Literal(5));

        Assert.Empty(Sized([(box, [Of(3)]), (box, [slots.Int]), (box, [text])]));
    }

    [Fact]
    public void ATypeWithoutStaticStorageSplitsNothing()
    {
        var plain = HandBuiltModel.Class("Plain<>");
        _ = Parameter(plain, "P");

        Assert.Empty(Sized([(plain, [Of(3)]), (plain, [Of(5)])]));
    }

    [Fact]
    public void ALengthKnownOnlyWhenTheProgramRunsSplitsByItself()
    {
        var run = slots.ArrayOf(slots.Capture(new LocalVariable("n", slots.Int)).Value);

        Assert.Equal([t], Sized([(box, [run])]));
    }

    [Fact]
    public void ALengthIsFoundInsideATupleAndInsideAnotherClosing()
    {
        var other = HandBuiltModel.Class("Other<>");
        var o = Counted(other, "O");
        var held = HandBuiltModel.Class("Held<>");
        _ = Parameter(held, "H");

        var found = Sized([
            (box, [new TupleType([slots.Int, Of(3)])]), (box, [new TupleType([slots.Int, Of(5)])]),
            (other, [slots.Closed(held, Of(3))]), (other, [slots.Closed(held, Of(5))])]);

        Assert.True(found.SetEquals([t, o]));
    }

    [Fact]
    public void AParameterThatPassesALengthOnTakesAWitnessAndOneThatPassesNoneDoesNot()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var o = Parameter(outer, "O");
        var idle = HandBuiltModel.Class("Idle<>");
        var i = Parameter(idle, "I");

        var found = Sized([(box, [Of(3)]), (box, [o]), (outer, [Of(5)]), (box, [i]), (idle, [slots.Int])]);

        Assert.True(found.SetEquals([t, o]));
    }

    [Fact]
    public void ADependentParameterStandsForTheValuesThatFillIt()
    {
        var grid = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Grid<>"), "N", slots.Int);
        var sized = slots.ArrayOf(grid.TypeParametersList[0]);

        Assert.Empty(Sized([(box, [sized]), (grid, [slots.Literal(3)])]));
        Assert.Equal([t], Sized([(box, [sized]), (grid, [slots.Literal(3)]), (grid, [slots.Literal(5)])]));
    }

    [Fact]
    public void AnAbstractsMethodSlotPassesItsLengthsToTheMethodThatAnswersIt()
    {
        var (slot, s) = Generic(new AbstractType("IVisit", "Probe", new Scope(null), null, null), "S");
        var (answer, a) = Generic(HandBuiltModel.Class("Visitor"), "A");

        var found = Sized([(box, [a]), (slot, [Of(3)]), (slot, [Of(5)])], [(slot, answer)]);

        Assert.True(found.SetEquals([t, a, s]));
    }

    [Fact]
    public void AStructOneOfWhoseClosingsIsZeroedOutsideMistSplitsNeitherItsStaticsNorTheOnesItReaches()
    {
        var tally = HandBuiltModel.Struct("Tally<>");
        var y = Counted(tally, "Y");
        var blank = HandBuiltModel.Class("Blank<>");
        var b = Parameter(blank, "B");
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills =
            [(tally, [Of(3)]), (tally, [Of(5)]), (box, [y]), (blank, [slots.Closed(tally, Of(5))])];

        Assert.True(Sized(fills).SetEquals([t, y]));
        Assert.Empty(Sized(fills, stackAllocated: [slots.Closed(tally, Of(3))]));

        b.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.Empty(Sized(fills));
    }

    [Theory]
    [InlineData("List<>", "Standard", true)]
    [InlineData("Queue<>", "System.Collections.Generic", false)]
    public void AStructInAListKeepsItsSplitAndOneInAnotherClrGenericDoesNot(string name, string space, bool splits)
    {
        var (fills, tally, _) = Listed(name, space);

        Assert.Equal(splits ? [tally] : [], Sized(fills));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnIntrinsicListEnumeratorCanSupplyAClrZero(bool intrinsic)
    {
        var (fills, counted, list) = Listed("List<>", "Standard");
        list.Modifiers = list.Modifiers with { IsIntrinsic = intrinsic };
        var enumerator = new StructType("Enumerator", "Standard", new Scope(null), list, null);
        var closing = new ConstructedType(enumerator, [], enclosing: new ConstructedType(list, fills[^1].Arguments));
        var named = LengthClosings.Enumerated([new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("e", closing))]).ToList();

        Assert.Equal(intrinsic ? fills[^1].Arguments : [], named);
        Assert.Equal(intrinsic ? [] : [counted], Sized(fills, stackAllocated: named));
    }

    [Fact]
    public void AStructADelegateIsClosedOnKeepsItsSplit()
    {
        var (fills, tally, predicate) = Listed("Predicate<>", "System");
        predicate.BaseType = new ClassType("MulticastDelegate", "System", new Scope(null), null, null);
        predicate.MethodsList.Add(new Method("Invoke", slots.Int, [], new MemberModifiers()) { DeclaringType = predicate });

        Assert.Equal([tally], Sized(fills));
    }

    [Fact]
    public void AClosingClrCodeConstructsSplitsNoStaticWhenItMentionsALength()
    {
        var lazy = HandBuiltModel.Class("Lazy<>");
        Parameter(lazy, "L").ClrConstructs = true;
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills = [(box, [Of(3)]), (box, [Of(5)])];

        Assert.Equal([t], Sized([.. fills, (lazy, [slots.Closed(box, slots.Int)])]));
        Assert.Empty(Sized([.. fills, (lazy, [slots.Closed(box, Of(5))])]));
        Assert.Empty(Sized(fills, constructedByClr: [slots.Closed(box, Of(3))]));
        Assert.Empty(Sized(fills, constructedByClr: [UnknownType.Instance]));
    }

    [Fact]
    public void AClosingClrCodeConstructsThroughAParameterOrAMemberSplitsNoStatic()
    {
        var (build, b) = Generic(HandBuiltModel.Class("Builder"), "B");
        var root = HandBuiltModel.Class("Root");
        root.FieldsList.Add(new Field("held", slots.Closed(box, Of(3)), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = root });
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills = [(box, [Of(3)]), (box, [Of(5)])];

        Assert.Empty(Sized([.. fills, (build, [slots.Closed(box, Of(3))])], constructedByClr: [b]));
        Assert.Empty(Sized(fills, constructedByClr: [root]));
    }

    [Fact]
    public void ABaseKeepsItsSplitOnlyWhereTheDerivedTypesConstructorRunsOrPassesNoLength()
    {
        var lone = HandBuiltModel.Class("Lone");
        lone.BaseType = slots.Closed(box, Of(3));
        var middle = HandBuiltModel.Class("Middle<>");
        middle.BaseType = slots.Closed(box, Parameter(middle, "M"));
        var root = HandBuiltModel.Class("Root");
        root.FieldsList.Add(new Field("held", lone, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = root });
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills = [(box, [Of(3)]), (box, [Of(5)])];

        Assert.Equal([t], Sized(fills, constructedByClr: [lone]));
        Assert.Empty(Sized(fills, constructedByClr: [lone], maySkip: true));
        Assert.Empty(Sized(fills, constructedByClr: [root], maySkip: true));
        Assert.Equal([t], Sized(fills, constructedByClr: [slots.Closed(middle, slots.Int)], maySkip: true));
    }

    [Fact]
    public void ABaseIsLeftWhereATypeParameterFilledWithTheDerivedTypeMaySkipItsConstructor()
    {
        var lone = HandBuiltModel.Class("Lone");
        lone.BaseType = slots.Closed(box, Of(3));
        var reader = HandBuiltModel.Class("Reader<>");
        var r = Parameter(reader, "R");
        r.ClrConstructs = true;
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills = [(box, [Of(3)]), (box, [Of(5)]), (reader, [lone])];

        Assert.Equal([t], Sized(fills));

        r.ClrMaySkipConstructor = true;

        Assert.Empty(Sized(fills));
    }

    private HashSet<TypeParameter> Sized(
        IReadOnlyList<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills,
        IReadOnlyList<(Method Slot, Method Answer)>? answers = null, IReadOnlyList<IMistType>? stackAllocated = null,
        IReadOnlyList<IMistType>? constructedByClr = null, bool maySkip = false)
    {
        var types = fills.Select(fill => fill.Definition).OfType<MemberType>().Append(box).Distinct();
        return ClosingWitnesses.Sized(SlotSensitivity.Discover([], types, fills, answers), fills, answers ?? [], stackAllocated ?? [],
            (constructedByClr ?? []).Select(type => new ClrConstructed(type, maySkip)));
    }

    private (List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> Fills, TypeParameter Counted, ClassType Generic) Listed(string name, string space)
    {
        var tally = HandBuiltModel.Struct("Tally<>");
        var y = Counted(tally, "Y");
        var generic = new ClassType(name, space, new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        _ = Parameter(generic, "E");
        return ([(tally, [Of(3)]), (tally, [Of(5)]), (generic, [slots.Closed(tally, Of(5))])], y, generic);
    }

    private ConstructedType Of(long length)
    {
        return slots.ArrayOf(slots.Literal(length));
    }

    private TypeParameter Counted(ConcreteType owner, string name)
    {
        owner.FieldsList.Add(new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner });
        return Parameter(owner, name);
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private static (Method Method, TypeParameter Parameter) Generic(MemberType host, string name)
    {
        var parameter = new TypeParameter(name, 0, new Scope(null), null);
        var method = new Method("Visit", UnknownType.Instance, [], new MemberModifiers()) { DeclaringType = host, Scope = host.Scope };
        method.TypeParametersList.Add(parameter);
        parameter.DeclaringMethod = method;
        host.MethodsList.Add(method);
        return (method, parameter);
    }
}