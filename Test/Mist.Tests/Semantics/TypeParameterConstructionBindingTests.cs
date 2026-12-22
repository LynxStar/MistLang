using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionBindingTests
{
    [Theory]
    [InlineData("none", "", "none")]
    [InlineData("class", "", "none")]
    [InlineData("none", "String", "none")]
    [InlineData("new()", "String", "new()")]
    [InlineData("new(Int32)", "", "new(int)")]
    [InlineData("new(Int32)", "String", "new(int)")]
    [InlineData("new(Int32)", "Int32,Int32", "new(int)")]
    [InlineData("new() new(Int32) new(Boolean)", "String", "new(), new(int), new(bool)")]
    [InlineData("struct", "Int32", "new()")]
    [InlineData("struct new(Int32)", "String", "new(), new(int)")]
    public void AConstructionNoConstraintPromises_IsRefusedAtTheExpression(string constraints, string arguments, string available)
    {
        var f = new BindingFragments();
        _ = Parameter(f, constraints);

        var error = Assert.IsType<ErrorExpression>(Construct(f, arguments));

        Assert.True(error.IsReported);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0687", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.StartsWith("No constructor constraint on type parameter 'T' matches arguments '(", diagnostic.Message, StringComparison.Ordinal);
        Assert.EndsWith($"Available constructor constraints: {available}.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new()", "")]
    [InlineData("class new()", "")]
    [InlineData("struct", "")]
    [InlineData("stampable", "")]
    [InlineData("new(Int32)", "Int32")]
    [InlineData("new(Int64)", "Int32")]
    [InlineData("new(String) new(Int64)", "Int32")]
    [InlineData("new(Int32) new(Int32,String)", "Int32,String")]
    public void AConstructionAConstraintPromises_IsAdmittedNamingNoConstructor(string constraints, string arguments)
    {
        var f = new BindingFragments();
        var parameter = Parameter(f, constraints);

        var creation = Assert.IsType<NewExpression>(Construct(f, arguments));

        Assert.Same(parameter, creation.Type);
        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnIntegerLiteralThatFitsTheSignature_IsAdmitted()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new(Byte)");

        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token("5");

        _ = Assert.IsType<NewExpression>(Construct(f, BindingFragments.Expression(literal)));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnArgumentThatAlreadyFailed_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new()");
        _ = f.Local("broken", f.Built.Type("Int32"), failed: true);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Value("broken")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AClauseAlreadyRefusedAtItsDeclaration_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        Parameter(f, "none").HasInvalidConstraints = true;

        _ = Assert.IsType<NewExpression>(Construct(f, ""));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static TypeParameter Parameter(BindingFragments f, string constraints)
    {
        var parameter = new TypeParameter("T", 0, f.Types, null);

        foreach(var written in constraints.Split(' '))
        {
            if(written.StartsWith("new(", StringComparison.Ordinal))
            {
                parameter.ConstraintsList.Add(new ConstructorConstraint(TypesOf(f, written[4..^1])));
            }
            else if(written != "none")
            {
                parameter.ConstraintsList.Add(new KeywordConstraint(Enum.Parse<TypeParameterConstraintKind>(written, ignoreCase: true)));
            }
        }

        f.Types.DeclareTopLevelType("T", parameter);
        return parameter;
    }

    private static List<IMistType> TypesOf(BindingFragments f, string names)
    {
        return names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => (IMistType)f.Built.Type(name)).ToList();
    }

    private static Expression Construct(BindingFragments f, string argumentTypes)
    {
        var types = TypesOf(f, argumentTypes);

        for(var i = 0; i < types.Count; i++)
        {
            _ = f.Local($"value{i}", types[i]);
        }

        return Construct(f, [.. types.Select((_, i) => Value($"value{i}"))]);
    }

    private static Expression Construct(BindingFragments f, params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("T");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return f.Bind(creation);
    }

    private static ExpressionNode Value(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }
}