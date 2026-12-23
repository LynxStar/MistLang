using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownClosingCopyTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly ClassType parent;
    private readonly IMistType text;

    public UnknownClosingCopyTests()
    {
        box = Generic("Box<>");
        parent = Generic("Base<>");
        text = slots.Refinements.Built.Type("String");
    }

    [Theory]
    [InlineData("view", "view", true)]
    [InlineData("view", "known", true)]
    [InlineData("view", "derived", false)]
    [InlineData("known", "known", false)]
    [InlineData("view", "derived generic", false)]
    [InlineData("view", "derived known", true)]
    [InlineData("view", "derived view", true)]
    [InlineData("unknown", "unknown", false)]
    [InlineData("unknown", "known", false)]
    public void ABaseIsCopiedOnlyWhereItsConstructorIsHandedAnObjectItsNominalClosingIsNot(string closing, string argument, bool copied)
    {
        Derived(Named(closing), Chained(parent, parent.TypeParametersList[0]), Named(closing), Named(argument));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABaseTakingATypeOverItsParameterIsCopiedForAViewOfThatType(bool unknown)
    {
        var argument = unknown ? UnknownType.Instance : slots.Int;
        var taken = slots.Closed(box, argument);
        Derived(argument, Chained(parent, slots.Closed(box, parent.TypeParametersList[0])), taken, taken);

        Assert.Equal(unknown, Copied(parent));
    }

    [Theory]
    [InlineData("unknown", "known", false, false)]
    [InlineData("unknown", "known", true, false)]
    [InlineData("view", "derived", false, false)]
    [InlineData("view", "derived", true, false)]
    [InlineData("view", "known", false, true)]
    [InlineData("view", "known", true, true)]
    [InlineData("view", "view", true, true)]
    public void ATupleIsJudgedByEachElementItHands(string closing, string argument, bool written, bool copied)
    {
        var target = new TupleType([Named(closing), slots.Int]);
        var held = new TupleType([Named(argument), slots.Int]);
        Expression value = written
            ? new TupleLiteralExpression(HandBuiltModel.Node(), [HandBuiltRefinements.Local(held.ElementTypes[0], "k"), HandBuiltModel.Literal(slots.Int, 3L)], [null, null], target)
            : HandBuiltRefinements.Local(held, "k");
        Derived(Named(closing), Chained(parent, new TupleType([parent.TypeParametersList[0], slots.Int])), target, value);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("derived", "derived generic", false)]
    [InlineData("derived", "derived known", true)]
    public void EachArmOfASwitchIsJudged(string first, string second, bool copied)
    {
        var view = Named("view");
        Derived(view, Chained(parent, parent.TypeParametersList[0]), view, new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Int, "n"),
            [Arm(Named(first)), Arm(Named(second))], view));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("view", true)]
    [InlineData("unknown", false)]
    public void AnArrayLiteralIsAViewWhereItsElementsAre(string element, bool copied)
    {
        var target = slots.Closed(slots.Array, Named(element), slots.Literal(1));
        Derived(Named(element), Chained(parent, slots.Closed(slots.Array, parent.TypeParametersList[0], slots.Literal(1))), target,
            new ArrayLiteralExpression(HandBuiltModel.Node(), Named(element), [HandBuiltRefinements.Local(Named("derived"), "k")], target));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyThatHandsItsOwnBaseAViewCopiesThatBaseToo(bool unknown)
    {
        var middle = Generic("Mid<>");
        var held = slots.Closed(box, middle.TypeParametersList[0]);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([middle.TypeParametersList[0], text]);
        middle.BaseType = slots.Closed(parent, held);
        Chain(middle, Chained(parent, parent.TypeParametersList[0]), held, HandBuiltRefinements.Local(held, "k"));
        _ = slots.Closed(middle, unknown ? UnknownType.Instance : slots.Int);

        Assert.Equal(unknown, Copied(parent));
    }

    private bool Copied(ClassType type)
    {
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        return UnionSpecialization.Specializes(type);
    }

    private IMistType Named(string name)
    {
        return name switch
        {
            "view" => slots.Closed(box, UnknownType.Instance),
            "known" => slots.Closed(box, slots.Int),
            "derived" => HandBuiltModel.Class("Y", slots.Closed(box, UnknownType.Instance)),
            "derived known" => HandBuiltModel.Class("Y", slots.Closed(box, slots.Int)),
            "derived generic" => Nested(UnknownType.Instance, slots.Int),
            "derived view" => Nested(UnknownType.Instance, UnknownType.Instance),
            _ => UnknownType.Instance,
        };
    }

    private IMistType Nested(IMistType held, IMistType argument)
    {
        var type = Generic("Z<>");
        type.BaseType = slots.Closed(box, held);
        return slots.Closed(type, argument);
    }

    private ClassType Generic(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }

    private static Constructor Chained(ClassType owner, IMistType taken)
    {
        var constructor = new Constructor(owner.Name, owner, [new Parameter("k", taken)], new MemberModifiers()) { DeclaringType = owner };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static SwitchArm Arm(IMistType type)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, HandBuiltRefinements.Local(type, "v"));
    }

    private void Derived(IMistType closing, Constructor chained, IMistType target, IMistType argument)
    {
        Derived(closing, chained, target, HandBuiltRefinements.Local(argument, "k"));
    }

    private void Derived(IMistType closing, Constructor chained, IMistType target, Expression argument)
    {
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, closing));
        Chain(derived, chained, target, argument);
        _ = slots.Refinements.Built.Model.RegisterType(derived);
    }

    private static void Chain(ClassType derived, Constructor chained, IMistType target, Expression argument)
    {
        var constructor = new Constructor(derived.Name, derived, [new Parameter("k", argument.Type)], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [target],
        };
        constructor.ChainArgumentsList.Add(argument);
        derived.ConstructorsList.Add(constructor);
    }
}