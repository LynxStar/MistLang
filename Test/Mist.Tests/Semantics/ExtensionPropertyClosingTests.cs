using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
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
}