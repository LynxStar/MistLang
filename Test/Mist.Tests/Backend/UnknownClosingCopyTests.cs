using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyThatHandsItsOwnBaseAViewCopiesThatBaseToo(bool unknown)
    {
        var middle = Generic("Mid<>");
        var held = slots.Closed(box, middle.TypeParametersList[0]);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([middle.TypeParametersList[0], text]);
        middle.BaseType = slots.Closed(parent, held);
        Chain(middle, Chained(parent, parent.TypeParametersList[0]), held, held);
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
            _ => UnknownType.Instance,
        };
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

    private void Derived(IMistType closing, Constructor chained, IMistType target, IMistType argument)
    {
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, closing));
        Chain(derived, chained, target, argument);
        _ = slots.Refinements.Built.Model.RegisterType(derived);
    }

    private static void Chain(ClassType derived, Constructor chained, IMistType target, IMistType argument)
    {
        var constructor = new Constructor(derived.Name, derived, [new Parameter("k", argument)], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [target],
        };
        constructor.ChainArgumentsList.Add(HandBuiltRefinements.Local(argument, "k"));
        derived.ConstructorsList.Add(constructor);
    }
}