using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionTests
{
    private readonly BindingFragments f = new();

    private readonly TypeParameter parameter;

    private readonly BindingContext binding;

    public TypeParameterConstructionTests()
    {
        var scope = new MethodScope(f.Types);
        parameter = new TypeParameter("T", 0, scope, null);
        scope.DeclareType("T", parameter);
        binding = new BindingContext(new BodyScope(scope), returnType: null);
    }

    [Fact]
    public void AConstantRecordsTheSignatureItSelectsAndNoConstructor()
    {
        Constrain(f.Built.Type("Byte"), f.Built.Type("Int64"));

        var creation = Assert.IsType<NewExpression>(Construct(Number("5")));

        Assert.Same(f.Built.Type("Byte"), Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IMistType>>(creation.ParameterTypes)));
        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnArgumentNoSignatureTakes_KeepsItsOwnTypeAndRecordsNoSignature()
    {
        Constrain(f.Built.Type("Int32"));
        Declare("text", f.Built.Type("String"));

        var creation = Assert.IsType<NewExpression>(Construct(Value("text")));

        Assert.Null(creation.ParameterTypes);
        Assert.Same(f.Built.Type("String"), Assert.Single(creation.Arguments).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ATieBetweenSignaturesIsRefusedAtTheExpression()
    {
        var left = new AbstractType("Left", "Probe", new Scope(null), null, null);
        var right = new AbstractType("Right", "Probe", new Scope(null), null, null);
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.AddRange([left, right]);
        Constrain(left, right);
        Declare("both", both);

        _ = Assert.IsType<ErrorExpression>(Construct(Value("both")));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0386", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Contains("constructor 'T' is ambiguous", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("(Left), (Right)", diagnostic.Message, StringComparison.Ordinal);
    }

    private void Constrain(params IMistType[] signatures)
    {
        parameter.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint([signature])));
    }

    private void Declare(string name, IMistType type)
    {
        binding.Scope.DeclareLocal(new LocalVariable(name, type), HandBuiltModel.Node(), f.Diagnostics);
    }

    private Expression Construct(params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("T");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return PostfixBinder.BindPostfix(new PostfixNode { Target = creation }, binding, f.Builder);
    }

    private static ExpressionNode Value(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }

    private static ExpressionNode Number(string lexeme)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(lexeme);
        return BindingFragments.Expression(literal);
    }
}