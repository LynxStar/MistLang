using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DefaultBindingOverrideTests
{
    [Fact]
    public void AnOverrideOfAConstructedBindingIsBoundAgainstTheClosedFieldInTheDeclaringTypesScope()
    {
        var f = new BindingFragments();
        var cell = HandBuiltModel.Class("Cell<>");
        _ = DeclarationFragments.Parameter(cell, cell.Scope, "V");
        var square = HandBuiltModel.Class("Square<>");
        square.FieldsList.Add(new Field("Item", DeclarationFragments.Parameter(square, square.Scope, "U"), default, default) { DeclaringType = square });
        var owner = new ClassType("Outer<>", "Probe", f.Types, null, null);
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        f.Register(cell);
        f.Register(owner);
        var held = f.Built.Interner.GetOrCreateConstructedType(cell, [parameter]);
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        creation.Type = BindingFragments.Name("Cell");
        creation.TypeArgs = BindingFragments.TypeArguments("T");
        var entry = new DefaultValueEntry("Item", new UnresolvedExpression(BindingFragments.Expression(creation)));
        owner.FieldsList.Add(new Field("Kept", square, default, default) { DeclaringType = owner });
        owner.DefaultBlock = new DefaultBlock(
            [new DefaultBindingEntry("Kept", f.Built.Interner.GetOrCreateConstructedType(square, [held]), [entry], new DefaultTypeBindingDefaultFieldInitializerNode())],
            new DefaultBlockDeclarationNode());

        MemberBinder.BindAll([owner], f.Builder);

        Assert.Same(held, Assert.IsType<NewExpression>(entry.Value).Type);
        Assert.Same(held, Assert.Single(MemberBinder.DefaultValues(owner, f.Built.Interner)).Type);
    }
}