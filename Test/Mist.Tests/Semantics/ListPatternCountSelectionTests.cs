using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ListPatternCountSelectionTests
{
    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, false, "Length")]
    [InlineData(Accessibility.Private, Accessibility.Public, false, "Count")]
    [InlineData(Accessibility.Public, Accessibility.Private, false, "Count")]
    [InlineData(Accessibility.Private, Accessibility.Public, true, "Length")]
    [InlineData(Accessibility.Public, Accessibility.Private, true, "Length")]
    public void LengthTakesPrecedenceWhenItsGetterIsAccessible(
        Accessibility lengthAccess, Accessibility getterAccess, bool insideDeclaringType, string expected)
    {
        var built = new HandBuiltModel();
        var receiver = HandBuiltModel.Class("Receiver");
        var length = Declare(receiver, built, "Length", lengthAccess, getterAccess);
        var count = Declare(receiver, built, "Count");
        var owner = insideDeclaringType ? receiver : HandBuiltModel.Class("Other");
        var matchSite = new BodyScope(new TypeScope(null, owner));

        var selected = Indexability.Count(receiver, matchSite);

        Assert.Same(expected == "Length" ? length : count, selected?.Property);
    }

    [Theory]
    [InlineData("Base", false, false)]
    [InlineData("Sibling", false, false)]
    [InlineData("Derived", false, true)]
    [InlineData("FurtherDerived", false, true)]
    [InlineData("ConstructedDerived", false, true)]
    [InlineData("ConstrainedDerived", false, true)]
    [InlineData("ConstrainedBase", false, false)]
    [InlineData("Base", true, false)]
    [InlineData("Derived", true, true)]
    public void ProtectedLengthRequiresAReceiverOfTheAccessingTypeOrItsSubclass(
        string receiverKind, bool nested, bool selectsLength)
    {
        var built = new HandBuiltModel();
        var parent = HandBuiltModel.Class("Base");
        var derived = HandBuiltModel.Class("Derived", parent);
        derived.TypeParametersList.Add(new TypeParameter("T", 0, derived.Scope, derived));
        var closed = built.Interner.GetOrCreateConstructedType(derived, [built.Type("Int32")]);
        var constrained = new TypeParameter("TReceiver", 0, derived.Scope, derived);
        constrained.ConstraintsList.Add(new TypeConstraint(receiverKind == "ConstrainedBase" ? parent : closed));
        MistType receiver = receiverKind switch
        {
            "Base" => parent,
            "Sibling" => HandBuiltModel.Class("Sibling", parent),
            "Derived" => derived,
            "FurtherDerived" => HandBuiltModel.Class("FurtherDerived", closed),
            "ConstructedDerived" => closed,
            _ => constrained,
        };
        var length = Declare(parent, built, "Length", Accessibility.Protected);
        var count = Declare(parent, built, "Count");
        var owner = nested ? new ClassType("Nested", "Probe", derived.Scope, derived, null) : derived;

        var selected = Indexability.Count(receiver, new TypeScope(null, owner));

        Assert.Same(selectsLength ? length : count, selected?.Property);
    }

    [Fact]
    public void DeclaringTypeCanAccessItsOwnProtectedLength()
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Base");
        var receiver = HandBuiltModel.Class("Derived", owner);
        var length = Declare(owner, built, "Length", getterAccess: Accessibility.Protected);
        _ = Declare(owner, built, "Count");

        var selected = Indexability.Count(receiver, new TypeScope(null, owner));

        Assert.Same(length, selected?.Property);
    }

    [Fact]
    public void InaccessibleLengthAndCountLeaveNoCountGetter()
    {
        var built = new HandBuiltModel();
        var receiver = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Derived", receiver);
        _ = Declare(receiver, built, "Length", Accessibility.Protected);
        _ = Declare(receiver, built, "Count", getterAccess: Accessibility.Protected);

        var selected = Indexability.Count(receiver, new TypeScope(null, owner));

        Assert.Null(selected);
    }

    private static Property Declare(
        ClassType owner, HandBuiltModel built, string name,
        Accessibility propertyAccess = Accessibility.Public, Accessibility getterAccess = Accessibility.Public)
    {
        var property = new Property(name, built.Type("Int32"), new MemberModifiers { Accessibility = propertyAccess })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = getterAccess },
        };
        owner.PropertiesList.Add(property);
        return property;
    }
}