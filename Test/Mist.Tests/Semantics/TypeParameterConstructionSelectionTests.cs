using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionSelectionTests
{
    private readonly BindingFragments f = new();

    private readonly TypeParameter parameter;

    public TypeParameterConstructionSelectionTests()
    {
        parameter = new TypeParameter("T", 0, f.Types, null);
        f.Types.DeclareTopLevelType("T", parameter);
    }

    [Theory]
    [InlineData("Byte", "Int64")]
    [InlineData("Int64", "Byte")]
    public void AConstantRecordsTheSignatureItSelectsAndNoConstructor(string first, string second)
    {
        Constrain([f.Built.Type(first)], [f.Built.Type(second)]);

        var creation = Assert.IsType<NewExpression>(Construct(Number("5")));

        Assert.Same(f.Built.Type("Byte"), Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IMistType>>(creation.ParameterTypes)));
        Assert.Null(creation.Constructor);
        Assert.False(creation.IsLeftToCSharp);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private void Constrain(params IMistType[][] signatures)
    {
        parameter.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint(signature)));
    }

    private Expression Construct(params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("T");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return f.Bind(creation);
    }

    private static ExpressionNode Number(string lexeme)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(lexeme);
        return BindingFragments.Expression(literal);
    }
}