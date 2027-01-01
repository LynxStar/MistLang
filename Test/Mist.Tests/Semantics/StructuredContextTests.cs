using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StructuredContextTests
{
    private readonly BindingFragments fragments = new();

    /// <summary>
    /// The written key is the value's target type, as a typed local's type is, so a lambda is judged as the pure
    /// function it is filed under.
    /// </summary>
    [Fact]
    public void ALambdaWrittenUnderAPureFunctionKeyTakesTheKeysType()
    {
        var integer = fragments.Built.Type("Int32");
        var alias = ParsedSyntax.Parse("type Step = pure func<int, int>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        fragments.Register(new TypeAlias("Step", "Probe", fragments.Types, null, alias)
        {
            AliasedType = fragments.Built.Interner.GetOrCreateFunctionType([integer], integer, isPure: true),
        });

        var scope = Assert.IsType<WithBlockStatement>(Assert.Single(fragments.BindStatements("with Step g = (int x) => x + 1;").Statements));

        Assert.True(scope.Value.Type is IFunctionType { IsPure: true }, TypeDisplay.Mist(scope.Value.Type));
    }

    [Theory]
    [InlineData("int r = Generic.Get<int>();")]
    [InlineData("Box<int> r = new Box<int>();")]
    [InlineData("func<int> r = Generic.Get<int>;")]
    public void ACallRecordsTheKeyItsCalleesClauseReadsThroughTheCallsOwnTypeArguments(string statement)
    {
        var generic = HandBuiltModel.Class("Generic");
        fragments.Register(generic);
        var get = CallFragments.Generic(generic, "Get", isStatic: true, ["T"], types => types[0], _ => []);
        get.ContextBindingsList.Add(new ContextBinding(get.TypeParametersList[0], "value"));

        var box = HandBuiltModel.Class("Box<>");
        fragments.Register(box);
        var typeParameter = CallFragments.Parameter(box, "T");
        var constructor = CallFragments.Constructor(box);
        constructor.ContextBindingsList.Add(new ContextBinding(typeParameter, "value"));

        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement(statement));
        var keys = declaration.Initializer switch
        {
            InvocationExpression call => call.ContextTypes,
            NewExpression allocation => allocation.ContextTypes,
            FunctionReferenceExpression reference => reference.ContextTypes,
            var other => throw new Xunit.Sdk.XunitException($"Unexpected initializer {other?.GetType().Name}"),
        };

        Assert.Equal("Standard.Int32", Assert.Single(keys).FullyQualifiedName);
    }

    [Theory]
    [InlineData("with var a = \"x\";")]
    [InlineData("with string a = \"x\";")]
    [InlineData("with (var a = \"x\") { }")]
    public void TheNameAWithDeclarationBindsIsMarkedAsStandingForAnAmbientValue(string statement)
    {
        var scope = Assert.IsType<WithBlockStatement>(Assert.Single(fragments.BindStatements(statement).Statements));

        Assert.True(scope.Binding!.IsContextBound);
    }

    [Fact]
    public void AnInferredOptionalReferencePushRetainsItsUnionKey()
    {
        var body = fragments.BindStatements("string? absent = void; with absent;");
        var scope = Assert.IsType<WithBlockStatement>(body.Statements.Last());
        var key = Assert.IsType<UnionType>(scope.KeyType);

        Assert.Contains(key.Constituents, type => type.FullyQualifiedName == "Standard.String");
        Assert.Contains(key.Constituents, type => type.FullyQualifiedName == "Standard.Void");
        Assert.Same(scope.Value.Type, scope.KeyType);
    }
}