using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StatementBinderDecisionTests
{
    private readonly BindingFragments f = new();

    private IMistType Int => f.Built.Type("Int32");

    private IMistType Optional => f.Built.Interner.GetOrCreateUnionType([Int, f.Built.Type("Void")]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnExplicitDiscardMarksTheBoundStatement(bool discard)
    {
        var value = Local("value", Int);
        var syntax = ParsedSyntax.Statement(discard ? "_ = value;" : "value;");

        var statement = Assert.IsType<ExpressionStatement>(Bind(syntax));

        Assert.Equal(discard, statement.IsExplicitDiscard);
        Assert.Same(value, Assert.IsType<LocalReferenceExpression>(statement.Expression).Local);
    }

    [Fact]
    public void AContextBlockMakesItsValueAmbientUnderTheValuesOwnTypeForAScopedBody()
    {
        var context = Local("ctx", Int);

        var with = Assert.IsType<WithBlockStatement>(Bind(ParsedSyntax.Statement("with (ctx) { var inner = ctx; }")));

        Assert.Same(context, Assert.IsType<LocalReferenceExpression>(with.Value).Local);
        Assert.Same(Int, with.KeyType);
        Assert.Null(with.Binding);
        var declared = Assert.IsType<LocalDeclarationStatement>(Assert.Single(with.Body.Statements));
        Assert.Equal("inner", declared.Local.Name);
        Assert.False(f.Scope.Locals.ContainsKey("inner"));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnElseIfIsTheNestedIfInTheElsePosition()
    {
        _ = Local("first", f.Built.Type("Boolean"));
        var second = Local("second", f.Built.Type("Boolean"));

        var outer = Assert.IsType<IfStatement>(Bind(ParsedSyntax.Statement("if (first) { } else if (second) { second; } else { }")));

        var nested = Assert.IsType<IfStatement>(outer.ElseBranch);
        Assert.Same(second, Assert.IsType<LocalReferenceExpression>(nested.Condition).Local);
        _ = Assert.Single(nested.ThenBranch.Statements);
        _ = Assert.IsType<Block>(nested.ElseBranch);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlainWriteOfAPossiblyVoidValueEndsTheCoalescingNarrowing(bool fromLocal)
    {
        var x = Local("x", Optional);
        _ = Local("maybe", Optional);
        _ = Bind(ParsedSyntax.Statement("x ??= 5;"));
        Assert.Same(Int, Bind(ParsedSyntax.Expression("x")).Type);

        _ = Bind(ParsedSyntax.Statement(fromLocal ? "x = maybe;" : "x = void;"));

        var read = Assert.IsType<LocalReferenceExpression>(Bind(ParsedSyntax.Expression("x")));
        Assert.Same(x, read.Local);
        Assert.Same(Optional, read.Type);
        Assert.False(read.IsNarrowed);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Unrestricted, OwnershipKind.Unrestricted)]
    public void AResultBuiltFromAnOwnedPayloadMakesItsUnannotatedLocalOwned(OwnershipKind payload, OwnershipKind expected)
    {
        var data = HandBuiltModel.Class("Data");
        f.Register(data);
        var result = new ClassType("Result<,>", "Standard", null, null, null);
        result.TypeParametersList.Add(new TypeParameter("T", 0, result.Scope, result));
        result.TypeParametersList.Add(new TypeParameter("E", 1, result.Scope, result));
        f.Register(result);
        _ = Local("data", data, payload);

        var declaration = Assert.IsType<LocalDeclarationStatement>(Bind(ParsedSyntax.Statement("Result<Data, String> r = data;")));

        _ = Assert.IsType<ResultConstructionExpression>(declaration.Initializer);
        Assert.Equal(expected, declaration.Local.Ownership);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("owned", OwnershipKind.Owned)]
    [InlineData("borrowed", OwnershipKind.Borrowed)]
    [InlineData("frozen", OwnershipKind.Frozen)]
    [InlineData("", OwnershipKind.Unrestricted)]
    public void ALocalDeclaredWithoutAValueHoldsTheTierItsDeclarationWrites(string tier, OwnershipKind expected)
    {
        var token = HandBuiltModel.Class("Token");
        f.Register(token);

        var declaration = Assert.IsType<LocalDeclarationStatement>(Bind(ParsedSyntax.Statement(tier.Length == 0 ? "Token t;" : $"{tier} Token t;")));

        Assert.Null(declaration.Initializer);
        Assert.Equal(expected, declaration.Local.Ownership);
        Assert.Equal(expected, declaration.Local.WrittenOwnership);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private LocalVariable Local(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        var local = new LocalVariable(name, type) { Ownership = ownership };
        f.Scope.DeclareLocal(local, HandBuiltModel.Node(30), f.Diagnostics);
        return local;
    }

    private Statement Bind(StatementNode node)
    {
        return StatementBinder.BindStatement(node, f.Binding, f.Builder);
    }

    private Expression Bind(ExpressionNode node)
    {
        return ExpressionBinder.BindExpression(node, f.Binding, f.Builder);
    }
}