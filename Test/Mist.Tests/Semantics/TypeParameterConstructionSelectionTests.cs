using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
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

    [Fact]
    public void ATieBetweenSignaturesIsRefusedAtTheExpression()
    {
        var left = new AbstractType("Left", "Probe", new Scope(null), null, null);
        var right = new AbstractType("Right", "Probe", new Scope(null), null, null);
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.AddRange([left, right]);
        Constrain([left], [right]);
        _ = f.Local("both", both);

        _ = Assert.IsType<ErrorExpression>(Construct(Value("both")));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0386", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Contains("constructor 'T' is ambiguous", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("(Left), (Right)", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AMethodGroupIsConvertedToTheFunctionTheSelectedSignatureTakes(int signatures)
    {
        var function = Function("Int32", "Int64");
        Constrain([.. new IMistType[][] { [function], [Function("String", "Int32")] }.Take(signatures)]);

        var creation = Assert.IsType<NewExpression>(Construct(Group("Int32", "Int64")));

        AssertTaken(function, Assert.Single(creation.Arguments));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AMethodGroupNoSignatureTakes_IsRefusedAtTheExpression(int signatures)
    {
        Constrain([.. new IMistType[][] { [Function("Int32", "Int32")], [Function("Int32", "Int64")] }.Take(signatures)]);

        _ = Assert.IsType<ErrorExpression>(Construct(Group("String", "String")));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0699", diagnostic.Number.Value);
        Assert.Contains("'(method group)'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueEnteringAResultIsConvertedToTheSignaturesType()
    {
        var result = Result();
        Constrain([result]);

        var creation = Assert.IsType<NewExpression>(Construct(Number("5")));

        Assert.Same(result, Assert.Single(creation.Arguments).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ArgumentsBesideOneOnlyCSharpCanPlace_AreStillConverted()
    {
        var (function, result) = (Function("Int32", "Int64"), Result());
        Constrain([function, result, function]);
        var lambda = new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value("x"), "Int32") };

        var creation = Assert.IsType<NewExpression>(Construct(Group("Int32", "Int64"), Number("5"), lambda));

        Assert.True(creation.IsLeftToCSharp);
        AssertTaken(function, creation.Arguments[0]);
        Assert.Same(result, creation.Arguments[1].Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AMethodGroupBesideASizedArrayIsConvertedToTheSelectedFunction()
    {
        var (function, array) = (Function("Int32", "Int64"), Array());
        Constrain([function, array], [function, f.Built.Type("String")]);

        var creation = Assert.IsType<NewExpression>(Construct(Group("Int32", "Int64"), Numbers()));

        AssertTaken(function, creation.Arguments[0]);
        Assert.Same(array, creation.ParameterTypes![1]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AValueEnteringAResultBesideASizedArrayIsConverted()
    {
        var (result, array) = (Result(), Array());
        Constrain([result, array], [result, f.Built.Type("String")]);

        var creation = Assert.IsType<NewExpression>(Construct(Number("5"), Numbers()));

        Assert.Same(result, creation.Arguments[0].Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ATieBesideASizedArrayIsRefusedAtTheExpression()
    {
        var array = Array();
        var left = new AbstractType("Left", "Probe", new Scope(null), null, null);
        var right = new AbstractType("Right", "Probe", new Scope(null), null, null);
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.AddRange([left, right]);
        Constrain([left, array], [right, array]);
        _ = f.Local("both", both);

        _ = Assert.IsType<ErrorExpression>(Construct(Value("both"), Numbers()));

        Assert.Equal("MIST0386", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AChoiceCSharpMakesBesideASizedArrayIsStillLeftToIt()
    {
        var array = Array();
        Constrain([array, f.Built.Type("Int64")], [array, f.Built.Type("UInt64")]);
        _ = f.Local("small", f.Built.Type("UInt16"));

        var creation = Assert.IsType<NewExpression>(Construct(Numbers(), Value("small")));

        Assert.Null(creation.ParameterTypes);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private IMistType Array()
    {
        var array = new ClassType(WellKnownTypes.Array.Name, WellKnownTypes.Array.Namespace, new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
        };
        array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true });
        _ = f.Built.Model.RegisterType(array);
        return f.Builder.Resolver.ConstructArray(f.Built.Type("Int32"), null);
    }

    private static ExpressionNode Numbers()
    {
        return BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode { Elements = new ArrayElementListNode { First = Number("1") } });
    }

    private static void AssertTaken(IMistType function, Expression argument)
    {
        var reference = Assert.IsType<FunctionReferenceExpression>(argument);
        Assert.Equal("Take", reference.Method.Name);
        Assert.Same(function, reference.Type);
    }

    private IMistType Function(string taken, string returns)
    {
        return f.Built.Interner.GetOrCreateFunctionType([f.Built.Type(taken)], f.Built.Type(returns));
    }

    private IMistType Result()
    {
        var definition = new ClassType("Result<,>", "Standard", new Scope(null), null, null);
        definition.TypeParametersList.AddRange([new TypeParameter("T", 0, definition.Scope, definition), new TypeParameter("E", 1, definition.Scope, definition)]);
        return f.Built.Interner.GetOrCreateConstructedType(definition, [f.Built.Type("Int32"), f.Built.Type("String")]);
    }

    private ExpressionNode Group(string taken, string returns)
    {
        var owner = HandBuiltModel.Class("Owner");
        _ = BindingFragments.Member(owner, "Take", f.Built.Type(returns), f.Built.Type(taken));
        _ = f.Local("owner", owner);
        var member = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
        member.Name = BindingFragments.Token("Take");
        return BindingFragments.Expression(BindingFragments.Identifier("owner"), member);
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