using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionPropertyClosingTests
{
    [Fact]
    public void TheBoundAccessPreservesTheArgumentsInferredFromTheSelectedReceiverView()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var view = new AbstractType("IMeasured<>", "Probe", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(view, view.Scope, "T");
        var gauge = HandBuiltModel.Class("Gauge");
        gauge.BaseAbstractTypes.Add(new ConstructedType(view, [integer]));

        var block = new ExtensionBlock("self", "", new Scope(null), null);
        var parameter = DeclarationFragments.Parameter(block, block.Scope, "TMeasured");
        var pattern = new ConstructedType(view, [parameter]);
        block.ResolvedReceiverType = pattern;
        var property = new Property("Size", integer, DeclarationFragments.Public);
        block.PropertiesList.Add(property);
        f.Built.Model.GetOrAddNamespace("").Extensions[pattern] = [block];

        var access = Assert.IsType<ExtensionPropertyAccessExpression>(PostfixBinder.BindMemberAccess(
            HandBuiltModel.Node(), f.Local("gauge", gauge), property.Name, f.Binding, f.Builder));

        Assert.Same(property, access.Property);
        Assert.Same(block, access.Block);
        Assert.NotNull(access.BlockClosing);
        Assert.Same(integer, access.BlockClosing.Apply(parameter, interner: null));
    }

    [Fact]
    public void APropertyTypedWithTheBlocksSlotIsTypedAtTheReceiversClosingSoAReadThroughItClosesTheSlotAgain()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var interner = f.Built.Interner;
        var box = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", integer);

        var block = new ExtensionBlock("self", "", new Scope(null), null);
        var slot = DeclarationFragments.Parameter(block, block.Scope, "N");
        slot.IsDependent = true;
        slot.Domain = integer;
        var pattern = interner.GetOrCreateConstructedType(box, [slot]);
        block.ResolvedReceiverType = pattern;
        var me = new Property("Me", pattern, DeclarationFragments.Public);
        var size = new Property("Size", integer, DeclarationFragments.Public);
        block.PropertiesList.Add(me);
        block.PropertiesList.Add(size);
        f.Built.Model.GetOrAddNamespace("").Extensions[pattern] = [block];

        var literal = interner.LiftLiteral(integer, 3L);
        var capture = new SlotCapture("n", integer, integer, f.Local("n", integer), position: 1).Value;

        foreach(var (receiver, closing) in new (string, IMistType)[] { ("literal", literal), ("runTime", capture) })
        {
            var closed = interner.GetOrCreateConstructedType(box, [closing]);
            var read = Assert.IsType<ExtensionPropertyAccessExpression>(PostfixBinder.BindMemberAccess(
                HandBuiltModel.Node(), f.Local(receiver, closed), me.Name, f.Binding, f.Builder));
            var chained = Assert.IsType<ExtensionPropertyAccessExpression>(PostfixBinder.BindMemberAccess(
                HandBuiltModel.Node(), read, size.Name, f.Binding, f.Builder));

            Assert.Same(closed, read.Type);
            Assert.NotNull(chained.BlockClosing);
            Assert.Same(closing, chained.BlockClosing.Apply(slot, interner));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void AnUnknownBlockSlotIsReadOnlyByAnInstancePropertyWhoseReceiverCarriesItDirectly(bool isStatic, bool nested, bool refused)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var interner = f.Built.Interner;
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", integer);
        var bag = HandBuiltModel.Class("Bag<>");
        _ = DeclarationFragments.Parameter(bag, bag.Scope, "T");
        IMistType receiver(IMistType argument)
        {
            var closed = interner.GetOrCreateConstructedType(box, [argument]);
            return nested ? interner.GetOrCreateConstructedType(bag, [closed]) : closed;
        }

        var block = new ExtensionBlock("self", "", new Scope(null), null);
        var slot = DeclarationFragments.Parameter(block, block.Scope, "N");
        slot.IsDependent = true;
        slot.Domain = integer;
        block.ResolvedReceiverType = receiver(slot);
        var size = new Property("Size", integer, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic });
        block.PropertiesList.Add(size);
        var found = new ExtensionPropertyResult(size, block, TypeSubstitution.ForParameters([slot], [new UnknownValueType(integer)]));
        var use = new SlotUse(found, f.Local("held", receiver(new UnknownValueType(integer))), interner);

        Assert.Equal(refused, SlotInference.RefuseUncarried(use, readsArguments: false, HandBuiltModel.Node(), f.Builder));
        Assert.Equal(
            refused ? [nested ? "'N' cannot be inferred from an argument of type 'Bag<Box<unknown>>'" : "'N' cannot be inferred from an argument of type 'Box<unknown>'"] : [],
            f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message.Split('.')[0]));
    }
}