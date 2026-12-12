using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        var f = new BindingFragments();
        var parent = HandBuiltModel.Class("Parent");
        var receiver = HandBuiltModel.Class("Receiver");
        receiver.BaseType = parent;
        var integer = Declare(receiver, f.Built.Type("Int32"), f.Built.Type("Int32"), new PropertyAccessor());
        var getter = readable ? new PropertyAccessor { Accessibility = privateGetter ? Accessibility.Private : Accessibility.Public } : null;
        var index = Declare(inherited ? parent : receiver, f.Built.Type("Index"), f.Built.Type("String"), getter);

        var selected = Indexability.SelectPosition(receiver, f.Scope, f.Builder);

        Assert.Same(selectsIndex ? index : integer, selected?.Selected);
    }

    [Fact]
    public void PositionalParameterIsMatchedAfterClosingTheBaseType()
    {
        var f = new BindingFragments();
        var parent = HandBuiltModel.Class("Parent");
        var parameter = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(parameter);
        var index = Declare(parent, parameter, parameter, new PropertyAccessor());
        var indexType = f.Built.Type("Index");
        var receiver = HandBuiltModel.Class("Receiver");
        receiver.BaseType = f.Built.Interner.GetOrCreateConstructedType(parent, [indexType]);
        _ = Declare(receiver, f.Built.Type("Int32"), f.Built.Type("String"), new PropertyAccessor());

        var selected = Assert.IsType<OverloadChoice<Indexer>>(Indexability.SelectPosition(receiver, f.Scope, f.Builder));

        Assert.Same(index, selected.Selected);
        Assert.Same(indexType, selected.Substitution.Apply(index.Type, f.Built.Interner));
    }

    private static Indexer Declare(MemberType owner, IMistType position, IMistType value, PropertyAccessor? getter)
    {
        var indexer = new Indexer(value, [new Parameter("position", position)], default) { DeclaringType = owner, Getter = getter };
        owner.IndexersList.Add(indexer);
        return indexer;
    }
}