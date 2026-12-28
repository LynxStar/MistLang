using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class StructuredContextTests : ProgramModelProbe
{
    public StructuredContextTests()
        : base("MistStructuredContext_")
    {
    }

    protected override string Fixtures { get; } = """
        public abstract Shape { string Describe(); }

        public class Circle : Shape
        {
            public string Describe() { return "circle"; }
        }

        public class Consumer
        {
            public static string Get() with string s { return s; }
        }
        """;

    protected override string Preamble { get; } = "";

    /// <summary>
    /// The written key is the value's target type, as a typed local's type is, so a lambda is judged as the pure
    /// function it is filed under.
    /// </summary>
    [Fact]
    [Trait("Tier", "3")]
    public void ALambdaWrittenUnderAPureFunctionKeyTakesTheKeysType()
    {
        var body = BodyIn("with Step g = (int x) => x + 1;", "type Step = pure func<int, int>;");
        var scope = Assert.IsType<WithBlockStatement>(body.Statements.Single());

        Assert.True(scope.Value.Type is IFunctionType { IsPure: true }, TypeDisplay.Mist(scope.Value.Type));
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("int r = Generic.Get<int>();")]
    [InlineData("Box<int> r = new Box<int>();")]
    [InlineData("func<int> r = Generic.Get<int>;")]
    public void ACallRecordsTheKeyItsCalleesClauseReadsThroughTheCallsOwnTypeArguments(string statement)
    {
        const string generics = """
            public class Generic { public static T Get<T>() with T value { return value; } }

            public class Box<T> { public Box() with T value { } }
            """;

        var keys = DeclarationIn(statement, generics).Initializer switch
        {
            InvocationExpression call => call.ContextTypes,
            NewExpression allocation => allocation.ContextTypes,
            FunctionReferenceExpression reference => reference.ContextTypes,
            var other => throw new Xunit.Sdk.XunitException($"Unexpected initializer {other?.GetType().Name}"),
        };

        Assert.Equal("Standard.Int32", Assert.Single(keys).FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void TheNameAClauseBindsIsMarkedAsStandingForAnAmbientValue()
    {
        var model = BuildModel(statement: "", extraTypes: "", extraPreamble: "", out _);
        var consumer = Assert.IsAssignableFrom<MemberType>(model.TypesByFQN["Probe.Consumer"]);
        var returned = Assert.IsType<ReturnStatement>(consumer.MethodsList.Single(method => method.Name == "Get").Body!.Statements.Single());

        Assert.True(Assert.IsType<LocalReferenceExpression>(returned.Value).Local.IsContextBound);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("with var a = \"x\";")]
    [InlineData("with string a = \"x\";")]
    [InlineData("with (var a = \"x\") { }")]
    public void TheNameAWithDeclarationBindsIsMarkedAsStandingForAnAmbientValue(string statement)
    {
        var scope = Assert.IsType<WithBlockStatement>(BodyIn(statement).Statements.Single());

        Assert.True(scope.Binding!.IsContextBound);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnInferredOptionalReferencePushRetainsItsUnionKey()
    {
        var body = BodyIn("string? absent = void; with absent;");
        var scope = Assert.IsType<WithBlockStatement>(body.Statements.Last());
        var key = Assert.IsType<UnionType>(scope.KeyType);

        Assert.Contains(key.Constituents, type => type.FullyQualifiedName == "Standard.String");
        Assert.Contains(key.Constituents, type => type.FullyQualifiedName == "Standard.Void");
        Assert.Same(scope.Value.Type, scope.KeyType);
    }
}