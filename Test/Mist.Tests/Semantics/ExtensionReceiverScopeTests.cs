using Mist.Common.Diagnostics;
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
public sealed class ExtensionReceiverScopeTests
{
    [Fact]
    public void InstanceMember_SeesTheReceiver()
    {
        var f = new BindingFragments();

        BindMethod(f, "{ return self.Size; }", isStatic: false);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void StaticMember_DoesNotSeeTheReceiver()
    {
        var f = new BindingFragments();

        BindMethod(f, "{ return self.Size; }", isStatic: true);

        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error).Number.Value);
    }

    [Fact]
    public void UnknownIdentifierInABody_IsReported()
    {
        var f = new BindingFragments();

        BindMethod(f, "{ return zzzNoSuchIdentifier; }", isStatic: false);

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

    private static void BindMethod(BindingFragments f, string text, bool isStatic)
    {
        var block = Extension(f);
        block.MethodsList.Add(new Method("Read", f.Built.Type("Int32"), [], DeclarationFragments.Public with { IsStatic = isStatic })
        {
            Scope = new MethodScope(block.Scope) { IsStatic = isStatic },
            Body = new Block(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseBlock)),
        });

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