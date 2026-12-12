using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ListPatternIndexerSelectionTests
{
    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    public void SelectsAnAccessibleIndexGetterBeforeTheIntGetter(bool inherited, bool readable, bool privateGetter, bool selectsIndex)
    {
        var built = new HandBuiltModel();
        var parent = HandBuiltModel.Class("Parent");
        var receiver = HandBuiltModel.Class("Receiver", parent);
        var integer = Declare(receiver, built.Type("Int32"), built.Type("Int32"), new PropertyAccessor());
        var getter = readable ? new PropertyAccessor { Accessibility = privateGetter ? Accessibility.Private : Accessibility.Public } : null;
        var index = Declare(inherited ? parent : receiver, built.Type("Index"), built.Type("String"), getter);

        var selected = Indexability.SelectPosition(receiver, new Scope(null), built.Interner);

        Assert.Same(selectsIndex ? index : integer, selected?.Selected);
    }

    [Theory]
    [InlineData(Accessibility.Protected, Accessibility.Public, false)]
    [InlineData(Accessibility.Public, Accessibility.Protected, false)]
    [InlineData(Accessibility.Protected, Accessibility.Public, true)]
    [InlineData(Accessibility.Public, Accessibility.Protected, true)]
    public void ProtectedIndexGetterRequiresAReceiverOfTheAccessingType(
        Accessibility indexAccess, Accessibility getterAccess, bool derivedReceiver)
    {
        var built = new HandBuiltModel();
        var parent = HandBuiltModel.Class("Parent");
        var owner = HandBuiltModel.Class("Derived", parent);
        var receiver = derivedReceiver ? owner : parent;
        var integer = Declare(parent, built.Type("Int32"), built.Type("Int32"), new PropertyAccessor());
        var index = Declare(parent, built.Type("Index"), built.Type("String"),
            new PropertyAccessor { Accessibility = getterAccess }, indexAccess);

        var selected = Indexability.SelectPosition(receiver, new TypeScope(null, owner), built.Interner);

        Assert.Same(derivedReceiver ? index : integer, selected?.Selected);
    }

    [Fact]
    public void PositionalParameterIsMatchedAfterClosingTheBaseType()
    {
        var built = new HandBuiltModel();
        var parent = HandBuiltModel.Class("Parent");
        var parameter = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(parameter);
        var index = Declare(parent, parameter, parameter, new PropertyAccessor());
        var indexType = built.Type("Index");
        var receiver = HandBuiltModel.Class("Receiver", built.Interner.GetOrCreateConstructedType(parent, [indexType]));
        _ = Declare(receiver, built.Type("Int32"), built.Type("String"), new PropertyAccessor());

        var selected = Assert.IsType<OverloadChoice<Indexer>>(Indexability.SelectPosition(receiver, new Scope(null), built.Interner));

        Assert.Same(index, selected.Selected);
        Assert.Same(indexType, selected.Substitution.Apply(index.Type, built.Interner));
    }

    private static Indexer Declare(
        MemberType owner, IMistType position, IMistType value, PropertyAccessor? getter, Accessibility access = Accessibility.Public)
    {
        var indexer = new Indexer(value, [new Parameter("position", position)], new MemberModifiers { Accessibility = access })
        {
            DeclaringType = owner,
            Getter = getter,
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }
}