using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class OwnedProvenanceParsedTests
{
    [Theory]
    [InlineData("owned Config c = shared;", true, false)]
    [InlineData("Config c = shared;", false, false)]
    [InlineData("owned Config c = a;", true, true)]
    public void OnlyOwnedLocalsCloneSharedInitializers(string text, bool owned, bool viaOwnedLocal)
    {
        var f = new BindingFragments();
        var (type, shared) = DeclareShared(f);

        LocalVariable declare(string statement, LocalVariable source)
        {
            var syntax = ParsedSyntax.Statement(statement);
            var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));
            Assert.Empty(f.Diagnostics.Admitted);
            Assert.Same(type, declaration.Local.Type);
            Assert.Equal(owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted, declaration.Local.Ownership);
            var value = owned && source == shared ? Assert.IsType<CloneExpression>(declaration.Initializer).Source : declaration.Initializer;
            Assert.Same(source, Assert.IsType<LocalReferenceExpression>(value).Local);
            return declaration.Local;
        }

        var source = viaOwnedLocal ? declare("owned Config a = shared;", shared) : shared;
        _ = declare(text, source);
    }

    [Theory]
    [InlineData("Sink.TakesOwned(shared)", "TakesOwned", true)]
    [InlineData("new Vault(shared)", "Vault", true)]
    [InlineData("Sink.TakesPlain(shared)", "TakesPlain", false)]
    public void OnlyOwnedParametersCloneSharedArguments(string text, string name, bool owned)
    {
        var f = new BindingFragments();
        var (type, shared) = DeclareShared(f);
        var parameter = new Parameter("c", type, new ParameterModifier(false, false, owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted));
        var syntax = ParsedSyntax.Postfix(text);
        Expression argument;
        if(name == "Vault")
        {
            var vault = HandBuiltModel.Class(name);
            var constructor = new Constructor(name, vault, [parameter], DeclarationFragments.Public) { DeclaringType = vault };
            vault.ConstructorsList.Add(constructor);
            f.Register(vault);

            var creation = Assert.IsType<NewExpression>(PostfixBinder.BindPostfix(syntax, f.Binding, f.Builder));
            Assert.Same(constructor, creation.Constructor);
            argument = Assert.Single(creation.Arguments);
        }
        else
        {
            var sink = HandBuiltModel.Class("Sink");
            var method = new Method(name, f.Built.Type("Void"), [parameter], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = sink };
            sink.MethodsList.Add(method);
            f.Register(sink);

            var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(syntax, f.Binding, f.Builder));
            Assert.Same(method, call.Method);
            argument = Assert.Single(call.Arguments);
        }

        Assert.Empty(f.Diagnostics.Admitted);
        var source = owned ? Assert.IsType<CloneExpression>(argument).Source : argument;
        Assert.Same(shared, Assert.IsType<LocalReferenceExpression>(source).Local);
    }

    private static (ClassType Type, LocalVariable Shared) DeclareShared(BindingFragments f)
    {
        var type = HandBuiltModel.Class("Config");
        type.MethodsList.Add(new Method("Clone", type, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = type });
        f.Register(type);

        var statement = ParsedSyntax.Statement("var shared = new Config();");
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(statement, f.Binding, f.Builder));
        Assert.Same(type, Assert.IsType<NewExpression>(declaration.Initializer).Type);
        Assert.Equal(OwnershipKind.Unrestricted, declaration.Local.Ownership);
        return (type, declaration.Local);
    }
}