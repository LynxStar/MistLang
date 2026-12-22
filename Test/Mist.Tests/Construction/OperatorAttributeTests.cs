using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class OperatorAttributeTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType host;
    private readonly ClassType mark;

    public OperatorAttributeTests()
    {
        host = new ClassType("Holder", "Probe", f.Types, null, null);
        mark = new ClassType("MarkAttribute", "Probe", new Scope(null), null, null)
        {
            BaseType = new ClassType("Attribute", "System", new Scope(null), null, null),
        };
        f.Types.DeclareTopLevelType(mark.Name, mark);
    }

    [Fact]
    public void AnAttributeWrittenOnAnOperatorIsDeclaredOnThatOperator()
    {
        var declaration = BindingFragments.At<OperatorDeclarationNode>();
        declaration.Attributes = [Marked()];
        declaration.Modifiers = [new StaticModifierModifierNode()];
        declaration.ReturnType = BindingFragments.TypeName("Int32");
        declaration.Symbol = new PlusOpOperatorSymbolNode();
        declaration.Parameters = new ParameterListNode { Parameter = Written("left"), Parameters = [Written("right")] };
        declaration.Body = Body();

        new OperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(declaration, host);

        AssertMarked(Assert.Single(host.OperatorsList));
    }

    [Fact]
    public void AnAttributeWrittenOnACastOperatorIsDeclaredOnThatOperator()
    {
        var declaration = BindingFragments.At<CastOperatorDeclarationNode>();
        declaration.Attributes = [Marked()];
        declaration.Modifiers = [new StaticModifierModifierNode()];
        declaration.CastKind = new ExplicitCastCastOperatorKindNode();
        declaration.TargetType = BindingFragments.TypeName("Int32");
        declaration.Parameters = new ParameterListNode { Parameter = Written("value"), Parameters = [] };
        declaration.Body = Body();

        new CastOperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(declaration, host);

        AssertMarked(Assert.Single(host.CastOperatorsList));
    }

    private void AssertMarked(Method declared)
    {
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(mark, Assert.Single(declared.DeclaredAttributesList).AttributeType);
        Assert.Empty(host.DeclaredAttributesList);
        Assert.All(declared.ParametersList, parameter => Assert.Empty(parameter.DeclaredAttributesList));
    }

    private DelegateResolver Delegates()
    {
        var resolver = f.Builder.Resolver;
        return new DelegateResolver(f.Builder, new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), resolver);
    }

    private static AttributeListNode Marked()
    {
        var attribute = BindingFragments.At<AttributeNode>(20);
        attribute.Name = BindingFragments.Name("Mark");
        return new AttributeListNode { Attribute = attribute };
    }

    private static ParameterNode Written(string name)
    {
        return new ParameterNode { Type = BindingFragments.TypeName("Int32"), Name = BindingFragments.Token(name) };
    }

    private static CallableBlockBodyCallableBodyNode Body()
    {
        return new CallableBlockBodyCallableBodyNode { Block = new BlockNode() };
    }
}