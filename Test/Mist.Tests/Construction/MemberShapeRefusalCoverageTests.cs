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
/// Operator arity follows the standard-library spec, Requirements 4.3, 4.4, 4.8 and 4.9. Extension
/// properties have no backing storage (extension-methods spec, Requirements 6.1, 6.2 and 20.3), so an
/// auto-accessor there is refused.
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberShapeRefusalCoverageTests
{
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
        Assert.Equal(1, diagnostic.Position().Start.Column);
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

        BuildProperty(Property($"public Int32 Doubled {{ {accessor}; }}"), block);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0342");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(24, diagnostic.Position().Start.Column);
        Assert.Equal(new NameValue("Doubled"), Assert.Single(diagnostic.Arguments));
    }

    [Theory]
    [InlineData("block")]
    [InlineData("expression")]
    public void ABodiedGetterOnAnExtensionPropertyIsAdmitted(string form)
    {
        var block = Extension();
        var getter = form == "block" ? "get { }" : "get => self;";

        BuildProperty(Property($"public Int32 Doubled {{ {getter} }}"), block);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(Assert.Single(block.PropertiesList).Getter!.IsAuto);
    }

    [Fact]
    public void AnAutoAccessorOnAClassPropertyIsAdmitted()
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);

        BuildProperty(Property("public Int32 Doubled { get; set; }"), holder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(Assert.Single(holder.PropertiesList).Getter!.IsAuto);
    }

    private ClassType BuildOperator(string symbol, int count)
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);
        var written = string.Join(", ", Enumerable.Range(0, count).Select(i => $"Int32 p{i}"));
        var declaration = ParsedSyntax.Parse($"public static Int32 operator {symbol}({written}) {{ }}",
            MistParser.WithPositions.ParseOperatorDeclaration);

        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new OperatorBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver)).Resolve(declaration, holder);
        return holder;
    }

    [Fact]
    public void AQualifiedPropertyAdmitsAPrivateSetterThatAnUnqualifiedPrivatePropertyRefuses()
    {
        f.Types.DeclareTopLevelType("Counter", new AbstractType("Counter", "Probe", new Scope(null), null, null));
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);

        BuildProperty(Property("private Int32 Doubled { get; private set; }"), holder);
        Assert.Equal("MIST0310", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);

        BuildProperty(Property("Int32 Counter.Doubled { get; private set; }"), holder);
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

    private static PropertyDeclarationNode Property(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePropertyDeclaration);
    }
}