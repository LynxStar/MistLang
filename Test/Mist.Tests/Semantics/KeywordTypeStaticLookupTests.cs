using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class KeywordTypeStaticLookupTests
{
    [Fact]
    public void AKeywordAndItsNominalNameSelectTheSameStaticExtension()
    {
        var f = new BindingFragments();
        var method = ExtensionMethod(f, "Meaning", isStatic: true);

        var keyword = Assert.IsType<InvocationExpression>(Bind(f, "int.Meaning()"));
        var nominal = Assert.IsType<InvocationExpression>(Bind(f, "Int32.Meaning()"));

        Assert.Same(method, keyword.Method);
        Assert.Same(nominal.Method, keyword.Method);
        var receiver = Assert.IsType<TypeReferenceExpression>(Assert.IsType<MemberAccessExpression>(keyword.Receiver).Receiver);
        Assert.Same(f.Built.Type("Int32"), receiver.ReferencedType);
        Assert.Empty(keyword.Arguments);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ADeclaredStaticPropertyBeatsAnExtensionAndKeepsTheRepresentedReceiver()
    {
        var f = new BindingFragments();
        var represented = f.Built.Type("Int32");
        var property = new Property("Meaning", represented, DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = represented };
        represented.PropertiesList.Add(property);
        _ = ExtensionMethod(f, "Meaning", isStatic: true);

        var access = Assert.IsType<MemberAccessExpression>(Bind(f, "int.Meaning"));

        Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Property);
        Assert.Same(represented, Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AKeywordWithoutARepresentedStaticMemberKeepsReflectedProperties()
    {
        var f = new BindingFragments();
        var property = ReflectionName(f);

        var access = Assert.IsType<MemberAccessExpression>(Bind(f, "string.Name"));

        Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Property);
        var literal = Assert.IsType<TypeLiteralExpression>(access.Receiver);
        Assert.Same(f.Built.Type("String"), literal.ReferencedType);
        Assert.Same(f.Built.Type("Type"), literal.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnInferredTypeValueLocalKeepsReflectionAndDoesNotBecomeAStaticReceiver()
    {
        var f = new BindingFragments();
        var property = ReflectionName(f);
        _ = ExtensionMethod(f, "Meaning", isStatic: true);
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(ParsedSyntax.Statement("var t = int;"), f.Binding, f.Builder));

        Assert.Same(f.Built.Type("Type"), declaration.Local.Type);
        Assert.Same(f.Built.Type("Int32"), Assert.IsType<TypeLiteralExpression>(declaration.Initializer).ReferencedType);
        var reflected = Assert.IsType<MemberAccessExpression>(Bind(f, "t.Name"));
        Assert.Same(property, Assert.IsType<PropertyResult>(reflected.Member).Property);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(reflected.Receiver).Local);
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        var missed = Assert.IsType<MemberAccessExpression>(Bind(f, "t.Meaning"));

        Assert.True(missed.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0301", diagnostic.Number.Value);
        Assert.Contains("'Type'", diagnostic.Message);
    }

    [Theory]
    [InlineData("declared")]
    [InlineData("extension")]
    [InlineData("property")]
    public void AKeywordStaticRouteDoesNotExposeTheRepresentedInstance(string memberKind)
    {
        var f = new BindingFragments();
        switch(memberKind)
        {
            case "declared":
                _ = BindingFragments.Member(f.Built.Type("Int32"), "OnlyInstance", f.Built.Type("Int32"));
                break;
            case "extension":
                _ = ExtensionMethod(f, "OnlyInstance", isStatic: false);
                break;
            case "property":
                _ = ExtensionProperty(f, "OnlyInstance", isStatic: false);
                break;
        }

        var access = Assert.IsType<MemberAccessExpression>(Bind(f, "int.OnlyInstance"));

        Assert.True(access.IsFailed);
        _ = Assert.IsType<NotFoundResult>(access.Member);
        _ = Assert.IsType<TypeReferenceExpression>(access.Receiver);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0301", diagnostic.Number.Value);
        Assert.Contains("'int'", diagnostic.Message);
    }

    [Fact]
    public void AStaticExtensionPropertyUsesTheRepresentedTypeReceiver()
    {
        var f = new BindingFragments();
        _ = ExtensionProperty(f, "Meaning", isStatic: false);
        var property = ExtensionProperty(f, "Meaning", isStatic: true);

        var access = Assert.IsType<ExtensionPropertyAccessExpression>(Bind(f, "int.Meaning"));

        Assert.Same(property, access.Property);
        Assert.Same(f.Built.Type("Int32"), Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnAmbiguousStaticExtensionPropertyIsReportedOnceAndStopsBeforeReflection()
    {
        var f = new BindingFragments();
        _ = ReflectionName(f);
        foreach(var rival in new[] { "One", "Two" })
        {
            f.Types.DeclareImport(rival);
            _ = ExtensionProperty(f, "Name", isStatic: true, rival);
        }

        var access = Assert.IsType<MemberAccessExpression>(Bind(f, "int.Name"));

        Assert.True(access.IsFailed);
        _ = Assert.IsType<AmbiguousResult>(access.Member);
        Assert.Same(f.Built.Type("Int32"), Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
        Assert.Equal("MIST0302", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AStaticExtensionPropertyIsExcludedFromAnInstanceReceiver()
    {
        var f = new BindingFragments();
        _ = ExtensionProperty(f, "Meaning", isStatic: true);
        _ = f.Local("value", f.Built.Type("Int32"));

        var access = Assert.IsType<MemberAccessExpression>(Bind(f, "value.Meaning"));

        Assert.True(access.IsFailed);
        _ = Assert.IsType<NotFoundResult>(access.Member);
        Assert.Equal("MIST0301", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnUnknownKeywordMemberIsReportedOnceAtTheSuffix()
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Parse($"{new string(' ', 52)}int.NoSuchMember", MistParser.WithPositions.ParsePostfix, "hand-built.mist");

        var access = Assert.IsType<MemberAccessExpression>(f.Bind(syntax.Target, [.. syntax.Suffix]));

        Assert.True(access.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0301", diagnostic.Number.Value);
        Assert.Contains("'int'", diagnostic.Message);
        Assert.Contains("'NoSuchMember'", diagnostic.Message);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 56), new LinePosition(1, 69)), diagnostic.Position());
    }

    [Fact]
    public void TheKeywordRouteDoesNotReclassifyOtherTypeLiteralShapes()
    {
        var f = new BindingFragments();
        _ = ExtensionMethod(f, "Meaning", isStatic: true);
        var named = BindingFragments.At<TypeLiteralExpressionPrimaryNode>();
        named.TypeRef = BindingFragments.TypeName("Int32");

        var access = Assert.IsType<MemberAccessExpression>(f.Bind(named, ParsedSyntax.Postfix("Int32.Meaning").Suffix[0]));

        _ = Assert.IsType<TypeLiteralExpression>(access.Receiver);
        Assert.True(access.IsFailed);
        Assert.Contains("'Type'", Assert.Single(f.Diagnostics.ToImmutableArray()).Message);
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        var syntax = ParsedSyntax.Postfix(text);
        return f.Bind(syntax.Target, [.. syntax.Suffix]);
    }

    private static Property ReflectionName(BindingFragments f)
    {
        var type = f.Built.Type("Type");
        var property = new Property("Name", f.Built.Type("String"), DeclarationFragments.Public) { DeclaringType = type };
        type.PropertiesList.Add(property);
        return property;
    }

    private static ExtensionBlock Extension(BindingFragments f, string namespaceName = "")
    {
        var represented = f.Built.Type("Int32");
        var block = new ExtensionBlock("self", namespaceName, f.Types, null)
        { ResolvedReceiverType = represented, CarrierName = "IntExtensions" };
        var ns = f.Built.Model.GetOrAddNamespace(namespaceName);
        if(!ns.Extensions.TryGetValue(represented, out var blocks))
        {
            blocks = [];
            ns.Extensions[represented] = blocks;
        }

        blocks.Add(block);
        return block;
    }

    private static Method ExtensionMethod(BindingFragments f, string name, bool isStatic)
    {
        var block = Extension(f);
        var method = new Method(name, f.Built.Type("Int32"), [], DeclarationFragments.Public with { IsStatic = isStatic })
        { Scope = block.Scope, DeclaringBlock = block };
        block.MethodsList.Add(method);
        return method;
    }

    private static Property ExtensionProperty(BindingFragments f, string name, bool isStatic, string namespaceName = "")
    {
        var property = new Property(name, f.Built.Type("Int32"), DeclarationFragments.Public with { IsStatic = isStatic });
        Extension(f, namespaceName).PropertiesList.Add(property);
        return property;
    }
}