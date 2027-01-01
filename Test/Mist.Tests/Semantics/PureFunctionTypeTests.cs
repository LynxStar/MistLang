using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PureFunctionTypeTests
{
    private readonly BindingFragments fragments = new();

    [Fact]
    public void ProgramModel_ALambdaBoundAgainstAPureFunctionTypeHasThatType()
    {
        var lambda = InitializerOf<LambdaExpression>("pure func<int, int> f = n => n + 1;");

        var type = Assert.IsAssignableFrom<IFunctionType>(lambda.Type);
        Assert.True(type.IsPure);
        Assert.StartsWith("pure func<", type.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramModel_APureLambdaHasAPureFunctionTypeWithoutATarget()
    {
        var lambda = InitializerOf<LambdaExpression>("var g = pure (int n) => n + 1;");

        Assert.True(lambda.IsPure);
        var type = Assert.IsAssignableFrom<IFunctionType>(lambda.Type);
        Assert.True(type.IsPure);
        Assert.StartsWith("pure func<", type.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramModel_ALocalLambdaIsRecordedAsLocalAndItsTypeIsNotPure()
    {
        var lambda = InitializerOf<LambdaExpression>("var l = local (int a) => a;");

        Assert.True(lambda.IsLocal);
        Assert.False(lambda.IsPure);
        Assert.False(Assert.IsAssignableFrom<IFunctionType>(lambda.Type).IsPure);
    }

    [Fact]
    public void ProgramModel_AMethodGroupConvertsToAPureFunctionType()
    {
        var ops = HandBuiltModel.Class("Ops");
        var integer = fragments.Built.Type("Int32");
        fragments.Register(ops);
        var inc = CallFragments.Method(ops, "Inc", integer, isStatic: true, integer);

        var reference = InitializerOf<FunctionReferenceExpression>("pure func<int, int> m = Ops.Inc;");

        Assert.Same(inc, reference.Method);
        Assert.True(Assert.IsAssignableFrom<IFunctionType>(reference.Type).IsPure);
    }

    [Fact]
    public void ProgramModel_AnAliasOfAPureFunctionTypeNamesThePureType()
    {
        var alias = fragments.BuildAlias("Step", "type Step = pure func<int, int>;");
        Assert.Empty(fragments.Errors());
        AssertPureFunction(alias.AliasedType);
    }

    [Fact]
    public void ProgramModel_PureBeforeAnAliasOfAPlainFunctionTypeMakesItPure()
    {
        var integer = fragments.Built.Type("Int32");
        var declaration = ParsedSyntax.Parse("type Plain = func<int, int>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        fragments.Register(new TypeAlias("Plain", "Probe", fragments.Types, null, declaration)
        {
            AliasedType = fragments.Built.Interner.GetOrCreateFunctionType([integer], integer),
        });

        var local = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("pure Plain t = n => n;")).Local;
        AssertPureFunction(local.Type);
    }

    [Fact]
    public void ALocalThroughAPureAliasHasThePureFunctionType()
    {
        var integer = fragments.Built.Type("Int32");
        var declaration = ParsedSyntax.Parse("type Step = pure func<int, int>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        fragments.Register(new TypeAlias("Step", "Probe", fragments.Types, null, declaration)
        {
            AliasedType = fragments.Built.Interner.GetOrCreateFunctionType([integer], integer, isPure: true),
        });

        var local = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("Step s = n => n;")).Local;
        AssertPureFunction(local.Type);
    }

    [Theory]
    [InlineData("pure Counter c = new Counter();", "Counter")]
    [InlineData("pure int n = 1;", "int")]
    [InlineData("var xs = new pure int[2];", "int")]
    public void ProgramModel_PureBeforeATypeThatIsNotAFunctionTypeIsRefused(string statement, string named)
    {
        var counter = HandBuiltModel.Class("Counter");
        _ = CallFragments.Constructor(counter);
        fragments.Register(counter);

        _ = fragments.BindStatement(statement);

        var error = Assert.Single(fragments.Errors());
        Assert.Equal("MIST0322", error.Number.Value);
        Assert.Contains(named, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pure func<int, int> f = local n => n + 1;")]
    [InlineData("var g = pure local (int n) => n + 1;")]
    public void ProgramModel_ALocalLambdaWhereAPureOneIsNeededIsTheWrittenConflict(string statement)
    {
        _ = fragments.BindStatement(statement);

        var error = Assert.Single(fragments.Errors());
        Assert.Equal("MIST0318", error.Number.Value);
    }

    private static void AssertPureFunction(IMistType? actual)
    {
        var type = Assert.IsAssignableFrom<IFunctionType>(actual);
        Assert.True(type.IsPure);
        Assert.StartsWith("pure func<", type.Name, StringComparison.Ordinal);
    }

    private T InitializerOf<T>(string statement) where T : Expression
    {
        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement(statement));

        return Assert.IsType<T>(declaration.Initializer);
    }
}