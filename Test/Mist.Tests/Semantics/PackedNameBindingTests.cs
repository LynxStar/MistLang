using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackedNameBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABareInheritedNameKeepsTheTypeThatWroteIt(bool property)
    {
        var built = new HandBuiltModel();
        var context = new BuilderContext(built.Model, new DiagnosticBag(), NullAmbientTypeProvider.Instance);
        var ancestor = HandBuiltModel.Struct("Base");
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        ancestor.FieldsList.Add(new Field("held", built.Type("Int32"), default, modifiers) { DeclaringType = ancestor });
        ancestor.PropertiesList.Add(new Property("Size", built.Type("Int32"), modifiers) { DeclaringType = ancestor });
        var owner = HandBuiltModel.Struct("Child");
        owner.BaseType = ancestor;

        var bound = IdentifierBinder.BindIdentifier(Assert.IsType<IdentifierExpressionPrimaryNode>(ParsedSyntax.Postfix(property ? "Size" : "held").Target), new BindingContext(new BodyScope(owner.Scope), null), context);

        Assert.Same(owner, property ? Assert.IsType<PropertyReferenceExpression>(bound).ImplicitReceiver
            : Assert.IsType<FieldReferenceExpression>(bound).ImplicitReceiver);
    }
}