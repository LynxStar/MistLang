using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class VariadicResidualRefusalTests
{
    [Fact]
    public void SpreadSuffixOnValueParameterIsRefusedAtItsDeclaration()
    {
        var f = Fixture();
        var parameters = ParsedSyntax.Parse("Ts... args", MistParser.WithPositions.ParseParameterList);

        var parameter = Assert.Single(new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics)
            .Resolve(parameters, f.Types));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0420", diagnostic.Number.Value);
        Assert.Contains("params", diagnostic.Message);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        Assert.True(parameter.IsFailed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TypeArgumentSpreadNeedsAnAbsorbingSlot(bool acceptsPack, bool construction)
    {
        var f = Fixture();
        var family = HandBuiltModel.Class("Family<>");
        family.TypeParametersList.Add(new TypeParameter("T", 0, family.Scope, family)
        {
            PackKind = acceptsPack ? TypePackKind.Unbracketed : TypePackKind.None,
            Domain = f.Built.Type("Type"),
        });
        f.Register(family);
        if(construction)
        {
            _ = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("new Family<Ts...>()"), f.Binding, f.Builder);
        }
        else
        {
            var type = ParsedSyntax.Parse("Family<Ts...>", MistParser.WithPositions.ParseTypeReference);
            _ = f.Builder.Resolver.Resolve(type, f.Types);
        }

        if(acceptsPack)
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
            Assert.Equal("MIST0421", diagnostic.Number.Value);
            Assert.Equal(construction ? 12 : 8, diagnostic.Position().Start.Column);
        }
    }

    [Theory]
    [InlineData("call")]
    [InlineData("group")]
    [InlineData("member-call")]
    [InlineData("member-group")]
    [InlineData("optional-call")]
    public void MethodTypeArgumentSpreadIsRefusedAtTheSpread(string route)
    {
        var f = Fixture();
        var owner = HandBuiltModel.Class("Api");
        var method = BindingFragments.Member(owner, "One", f.Built.Type("Int32"));
        method.TypeParametersList.Add(new TypeParameter("T", 0, method.Scope!, null));
        f.Binding.Scope = new BodyScope(new TypeScope(f.Scope, owner));
        _ = f.Local("api", route == "optional-call"
            ? f.Built.Interner.GetOrCreateUnionType([owner, f.Built.Type("Void")])
            : owner);
        using var target = f.Binding.PushTargetType(new FunctionType([], f.Built.Type("Int32")));

        var syntax = route switch
        {
            "call" => ParsedSyntax.Postfix("One<Ts...>()"),
            "group" => ParsedSyntax.StatementPostfix("One<Ts...>;"),
            "member-call" => ParsedSyntax.Postfix("api.One<Ts...>()"),
            "member-group" => ParsedSyntax.StatementPostfix("api.One<Ts...>;"),
            _ => ParsedSyntax.Postfix("api?.One<Ts...>()"),
        };
        var result = PostfixBinder.BindPostfix(syntax, f.Binding, f.Builder);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0421", diagnostic.Number.Value);
        var column = route switch { "call" or "group" => 5, "optional-call" => 10, _ => 9 };
        Assert.Equal(column, diagnostic.Position().Start.Column);
        Assert.True(PriorFailure.Of(result));
        Assert.Empty(f.Built.Model.GenericCalls.All());
    }

    [Fact]
    public void MethodSpreadKeepsItsClosingSymbolicBesideAFixedOverload()
    {
        var f = Fixture();
        var owner = HandBuiltModel.Class("Api");
        var fixedMethod = BindingFragments.Member(owner, "One", f.Built.Type("Int32"), f.Built.Type("Int32"));
        fixedMethod.TypeParametersList.Add(new TypeParameter("T", 0, fixedMethod.Scope!, null));
        var packMethod = BindingFragments.Member(owner, "One", f.Built.Type("Int32"));
        packMethod.TypeParametersList.Add(new TypeParameter("Us", 0, packMethod.Scope!, null)
        {
            PackKind = TypePackKind.Unbracketed,
        });
        f.Binding.Scope = new BodyScope(new TypeScope(f.Scope, owner));

        var result = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("One<Ts...>()"), f.Binding, f.Builder);

        var invocation = Assert.IsType<InvocationExpression>(result);
        Assert.Same(packMethod, invocation.Method);
        var recorded = Assert.Single(f.Built.Model.GenericCalls.All());
        var closing = Assert.IsType<LiftedType>(Assert.Single(recorded.TypeArguments));
        var elements = Assert.IsType<TypePackValue>(closing.Value).Elements;
        _ = Assert.IsType<SpreadType>(Assert.Single(elements));
        Assert.Empty(f.Built.Model.VariadicUses.All());
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static BindingFragments Fixture()
    {
        var f = new BindingFragments();
        f.Register(new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed });
        return f;
    }
}