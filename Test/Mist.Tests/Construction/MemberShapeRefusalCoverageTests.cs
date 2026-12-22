using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// Operator arity follows the standard-library spec, Requirements 4.3, 4.4, 4.8 and 4.9: only '-' and
/// '!' are unary and only '!' is not binary. Extension properties have no backing storage
/// (extension-methods spec, Requirements 6.1, 6.2 and 20.3), so an auto-accessor there is refused at
/// the accessor while a bodied getter and an ordinary auto-property are admitted.
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberShapeRefusalCoverageTests
{
    private const int DeclarationOffset = 40;
    private const int ParameterOffset = 70;
    private const int AccessorOffset = 90;

    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("+", 1, "Operator expects 2 parameter(s) but has 1.")]
    [InlineData("*", 1, "Operator expects 2 parameter(s) but has 1.")]
    [InlineData("==", 1, "Operator expects 2 parameter(s) but has 1.")]
    [InlineData("&&", 1, "Operator expects 2 parameter(s) but has 1.")]
    [InlineData("!", 2, "Operator expects 1 parameter(s) but has 2.")]
    [InlineData("+", 0, "Operator expects 2 parameter(s) but has 0.")]
    [InlineData("+", 3, "Operator expects 2 parameter(s) but has 3.")]
    [InlineData("-", 0, "Operator expects 1 or 2 parameter(s) but has 0.")]
    [InlineData("-", 3, "Operator expects 1 or 2 parameter(s) but has 3.")]
    public void AnOperatorWithTheWrongArityForItsSymbolIsRefusedOnceAtTheDeclaration(string symbol, int count, string message)
    {
        _ = BuildOperator(symbol, count);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0334", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(DeclarationOffset + 1, diagnostic.Position().Start.Column);
        Assert.Equal(message, diagnostic.Message);
    }

    [Theory]
    [InlineData("+", 2)]
    [InlineData("==", 2)]
    [InlineData("&&", 2)]
    [InlineData("-", 1)]
    [InlineData("-", 2)]
    [InlineData("!", 1)]
    public void AnOperatorWithAnArityItsSymbolTakesIsAdmitted(string symbol, int count)
    {
        var holder = BuildOperator(symbol, count);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(count, Assert.Single(holder.OperatorsList).ParametersList.Count);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("init")]
    public void AnAutoAccessorOnAnExtensionPropertyIsRefusedAtTheAccessor(string accessor)
    {
        var block = Extension();

        BuildProperty(Property(AutoAccessor(accessor)), block);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0342");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(AccessorOffset + 1, diagnostic.Position().Start.Column);
        Assert.Equal(new NameValue("Doubled"), Assert.Single(diagnostic.Arguments));
    }

    [Theory]
    [InlineData("block")]
    [InlineData("expression")]
    public void ABodiedGetterOnAnExtensionPropertyIsAdmitted(string form)
    {
        var block = Extension();
        AccessorDeclarationNode getter = form == "block"
            ? new BlockGetAccessorAccessorDeclarationNode { Body = new BlockNode() }
            : new ExpressionGetAccessorAccessorDeclarationNode { Expression = BindingFragments.Expression(BindingFragments.Identifier("self")) };

        BuildProperty(Property(getter), block);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(Assert.Single(block.PropertiesList).Getter!.IsAuto);
    }

    [Fact]
    public void AnAutoAccessorOnAClassPropertyIsAdmitted()
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);

        BuildProperty(Property(AutoAccessor("get"), AutoAccessor("set")), holder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(Assert.Single(holder.PropertiesList).Getter!.IsAuto);
    }

    private ClassType BuildOperator(string symbol, int count)
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);
        var declaration = BindingFragments.At<OperatorDeclarationNode>(DeclarationOffset);
        declaration.Modifiers = [new PublicModifierModifierNode(), new StaticModifierModifierNode()];
        declaration.ReturnType = BindingFragments.TypeName("Int32");
        declaration.Symbol = Symbol(symbol);
        declaration.Parameters = Parameters(count);
        declaration.Body = new CallableBlockBodyCallableBodyNode { Block = new BlockNode() };

        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new OperatorBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver)).Resolve(declaration, holder);
        return holder;
    }

    private static OperatorSymbolNode Symbol(string symbol)
    {
        return symbol switch
        {
            "+" => new PlusOpOperatorSymbolNode(),
            "-" => new MinusOpOperatorSymbolNode(),
            "*" => new StarOpOperatorSymbolNode(),
            "==" => new EqualEqualOpOperatorSymbolNode(),
            "&&" => new LogicalAndOpOperatorSymbolNode(),
            "!" => new ExclamationOpOperatorSymbolNode(),
            _ => throw new ArgumentException("Unknown operator symbol", nameof(symbol)),
        };
    }

    private static ParameterListNode? Parameters(int count)
    {
        if(count == 0)
        {
            return null;
        }

        var parameters = Enumerable.Range(0, count).Select(i =>
        {
            var parameter = BindingFragments.At<ParameterNode>(ParameterOffset + i * 10);
            parameter.Type = BindingFragments.TypeName("Int32");
            parameter.Name = BindingFragments.Token($"p{i}");
            return parameter;
        }).ToList();

        return new ParameterListNode { Parameter = parameters[0], Parameters = [.. parameters.Skip(1)] };
    }

    [Fact]
    public void AQualifiedPropertyAdmitsAPrivateSetterThatAnUnqualifiedPrivatePropertyRefuses()
    {
        f.Types.DeclareTopLevelType("Counter", new AbstractType("Counter", "Probe", new Scope(null), null, null));
        var setter = BindingFragments.At<AutoSetAccessorAccessorDeclarationNode>(AccessorOffset);
        setter.AccessorModifier = new PrivateModifierModifierNode();
        var property = Property(AutoAccessor("get"), setter);
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);

        property.Modifiers = [new PrivateModifierModifierNode()];
        BuildProperty(property, holder);
        Assert.Equal("MIST0310", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);

        property.Modifiers = [];
        property.Closing = new ClosingQualifierNode { AbstractName = BindingFragments.Token("Counter") };
        BuildProperty(property, holder);
        _ = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(Accessibility.Private, holder.PropertiesList[1].Setter!.Accessibility);
    }

    private void BuildProperty(PropertyDeclarationNode declaration, IMethodHost host)
    {
        new PropertyBuilder(f.Builder, f.Builder.Resolver, new AccessorBuilder(f.Builder)).Resolve(declaration, host);
    }

    private ExtensionBlock Extension()
    {
        var assembly = new AssemblyScope(new ProgramScope(f.Built.Model), new MistAssembly("Owner", MistAssemblyKind.Self), f.Built.Model, new DiagnosticBag());
        var file = new FileScope(assembly, f.Built.Model, new DiagnosticBag());
        file.DeclareTopLevelType("Int32", f.Built.Type("Int32"));
        return new ExtensionBlock("self", "Probe", new ExtensionScope(file), null)
        {
            ResolvedReceiverType = f.Built.Type("Int32"),
        };
    }

    private static BlockPropertyPropertyDeclarationNode Property(params AccessorDeclarationNode[] accessors)
    {
        var property = BindingFragments.At<BlockPropertyPropertyDeclarationNode>(DeclarationOffset);
        property.Modifiers = [new PublicModifierModifierNode()];
        property.Type = BindingFragments.TypeName("Int32");
        property.Name = BindingFragments.Token("Doubled");
        property.Accessors = [.. accessors];
        return property;
    }

    private static AccessorDeclarationNode AutoAccessor(string accessor)
    {
        return accessor switch
        {
            "get" => BindingFragments.At<AutoGetAccessorAccessorDeclarationNode>(AccessorOffset),
            "set" => BindingFragments.At<AutoSetAccessorAccessorDeclarationNode>(AccessorOffset),
            "init" => BindingFragments.At<AutoInitAccessorAccessorDeclarationNode>(AccessorOffset),
            _ => throw new ArgumentException("Unknown accessor", nameof(accessor)),
        };
    }
}