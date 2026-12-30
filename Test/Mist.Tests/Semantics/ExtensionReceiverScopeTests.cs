using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionReceiverScopeTests
{
    [Fact]
    public void InstanceMember_SeesTheReceiver()
    {
        var f = new BindingFragments();

        BindMethod(f, "public int Read() { return self.Size; }");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void StaticMember_DoesNotSeeTheReceiver()
    {
        var f = new BindingFragments();

        BindMethod(f, "public static int Read() { return self.Size; }");

        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error).Number.Value);
    }

    [Fact]
    public void UnknownIdentifierInABody_IsReported()
    {
        var f = new BindingFragments();

        BindMethod(f, "public int Read() { return zzzNoSuchIdentifier; }");

        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error).Number.Value);
    }

    [Fact]
    public void PropertyAccessorBody_IsBoundToo()
    {
        var f = new BindingFragments();
        var block = Extension(f);
        var property = new Property("Doubled", f.Built.Type("Int32"), DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(ParsedSyntax.Expression("zzzNoSuchIdentifier")) },
        };
        block.PropertiesList.Add(property);

        MemberBinder.BindExtensions([block], f.Builder);

        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error).Number.Value);
    }

    private static void BindMethod(BindingFragments f, string text)
    {
        var block = Extension(f);
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        var builder = new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver));
        builder.Resolve(declaration, block);
        _ = Assert.Single(block.MethodsList);

        MemberBinder.BindExtensions([block], f.Builder);
    }

    private static ExtensionBlock Extension(BindingFragments f)
    {
        var greeting = HandBuiltModel.Class("Greeting");
        greeting.FieldsList.Add(new Field("Size", f.Built.Type("Int32"), default, DeclarationFragments.Public) { DeclaringType = greeting });
        var declaration = ParsedSyntax.Parse("extension(Greeting self) { }", MistParser.WithPositions.ParseExtensionBlockDeclaration);
        return new ExtensionBlock("self", "Probe", new ExtensionScope(f.Types), declaration)
        {
            ResolvedReceiverType = greeting,
            Receiver = new LocalVariable("self", greeting),
        };
    }
}