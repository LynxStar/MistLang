// Tier 3 (Component): where a clone is inserted and where it must not be. Asserted on the MODEL,
// because the question is whether a copy happens at all -- and an omitted clone reads as correct
// output until something mutates the source and reads the binding.

using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ImplicitCloneTests : ProgramModelProbe
{
    public ImplicitCloneTests()
        : base("MistImplicitClone_")
    {
    }

    protected override string Fixtures { get; } = """
        public class Config : IClonable<Config>
        {
            public int Timeout;

            public Config Clone() { return new Config(); }
        }

        public class Plain
        {
            public int Value;
        }

        public class Bare
        {
            public int Value;

            public Bare Clone() { return new Bare(); }
        }

        public class Sink
        {
            public static void TakesOwned(owned Config c) { }

            public static void TakesPlain(Config c) { }

            public static owned Config Produce() { return new Config(); }

            public static owned Gear Make() { return new Gear(); }
        }

        public class Vault
        {
            public Vault(owned Config c) { }
        }

        public owned class Gear : IClonable<Gear>
        {
            public int Teeth;

            public owned Gear Clone() { return new Gear(); }
        }

        public owned class Keeper
        {
            public owned Gear Held;
            public Gear Plain;

            public Keeper()
            {
                this.Held = new Gear();
                this.Plain = new Gear();
            }
        }

        public owned class Engine
        {
            public int Rpm;
        }

        public owned struct Margin
        {
            public Engine Edge;
        }

        public class Shop
        {
            public static owned Margin Give(borrowed Margin m) { return m; }

            public static owned Margin Make() { return new Margin(); }
        }

        public owned class Seeded
        {
            public static Config Source = new Config();
            public owned Config Seed = Source;
        }
        """;

    protected override string Preamble { get; } = "var shared = new Config();";

    [Fact]
    public void ANonOwnedSourceIsClonedIntoAnOwnedBinding()
    {
        _ = Assert.IsType<CloneExpression>(InitializerOf("owned Config c = shared;"));
    }

    [Fact]
    public void APlainBindingIsNotCloned()
    {
        _ = Assert.IsType<LocalReferenceExpression>(InitializerOf("Config c = shared;"));
    }

    [Theory]
    [InlineData("owned Config c = new Config();")]
    [InlineData("owned Config c = shared.Clone();")]
    [InlineData("Bare b = new Bare();\nowned Bare c = b.Clone();")]
    [InlineData("owned Config c = Sink.Produce();")]
    [InlineData("owned Config a = shared;\nowned Config c = a;")]
    public void AnOwnedSourceIsNotClonedAgain(string statements)
    {
        var declaration = DeclarationIn(statements, extraTypes: "");

        Assert.IsNotType<CloneExpression>(declaration.Initializer);
    }

    [Theory]
    [InlineData("Sink.TakesOwned(shared);")]
    [InlineData("var v = new Vault(shared);")]
    public void AnOwnedParameterClonesItsArgument(string statement)
    {
        Assert.Contains(ArgumentsIn(statement), argument => argument is CloneExpression);
    }

    [Fact]
    public void APlainParameterDoesNot()
    {
        Assert.DoesNotContain(
            ArgumentsIn("Sink.TakesPlain(shared);"), argument => argument is CloneExpression);
    }

    // Intrinsic immutable values are deliberately excluded from implicit cloning. samples/Ownership
    // exercises the Standard string clone contract; this class checks clone insertion for mutable types.

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("owned var origin = new Gear();\nborrowed Gear lent = origin;\nvar k = new Keeper();\nk.Held = lent;")]
    [InlineData("owned var origin = new Gear();\nborrowed Gear lent = origin;\nvar k = new Keeper();\nk.Plain = lent;")]
    [InlineData("var e = new Engine();\nowned var pair = (new Engine(), 1);\npair.Item1 = e;")]
    [InlineData("owned Config c = new Config();\nc = shared;")]
    public void ANonOwnedSourceIsClonedWhenAssignedToAnOwnedSlot(string statements)
    {
        _ = Assert.IsType<CloneExpression>(LastAssignmentIn(statements).Value);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("owned var origin = new Gear();\nvar k = new Keeper();\nk.Held = origin.Clone();")]
    [InlineData("var k = new Keeper();\nk.Held = Sink.Make();")]
    [InlineData("var k = new Keeper();\nk.Held = new Gear();")]
    public void AnAssignmentNeedingNoCloneIsLeftAlone(string statements)
    {
        Assert.IsNotType<CloneExpression>(LastAssignmentIn(statements).Value);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnOwnedInitializerEntryClonesItsValue()
    {
        var creation = Assert.IsType<NewExpression>(InitializerOf("owned var origin = new Gear();\nborrowed Gear lent = origin;\nvar k = new Keeper { Held = lent };"));

        _ = Assert.IsType<CloneExpression>(Assert.Single(creation.Initializer).Value);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnOwnedFieldInitializerClonesASharedSource()
    {
        var model = BuildModel("", extraTypes: "", extraPreamble: "", out _);
        var seeded = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Seeded"]);

        _ = Assert.IsType<CloneExpression>(seeded.FieldsList.Single(field => field.Name == "Seed").Initializer);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("var k = new Keeper();\nGear read = k.Held;", true)]
    [InlineData("owned var k = new Keeper();\nGear read = k.Held;", false)]
    public void AnOwnedFieldReadThroughAHolder_IsClonedOnlyWhereTheHolderIsShared(string statements, bool cloned)
    {
        Assert.Equal(cloned, InitializerOf(statements) is CloneExpression);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("Give", true)]
    [InlineData("Make", false)]
    public void AStructReturnedOwnedIsConstructedFromItsSource(string member, bool cloned)
    {
        var model = BuildModel("", extraTypes: "", extraPreamble: "", out _);
        var shop = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Shop"]);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(shop.MethodsList.Single(method => method.Name == member).Body!.Statements));

        Assert.Equal(cloned, returned.Value is CloneExpression);
    }

    private AssignmentExpression LastAssignmentIn(string statements)
    {
        return BodyIn(statements).Statements.OfType<ExpressionStatement>().Select(statement => statement.Expression).OfType<AssignmentExpression>().Last();
    }

    private Expression? InitializerOf(string statements)
    {
        return DeclarationIn(statements, extraTypes: "").Initializer;
    }

    /// <summary>
    /// The LAST statement's call. The preamble constructs the shared value, which is itself a call
    /// with no arguments, so taking the first one finds that instead of the statement under test.
    /// </summary>
    private IReadOnlyList<Expression> ArgumentsIn(string statement)
    {
        var last = BodyIn(statement).Statements[^1];

        var expression = last switch
        {
            ExpressionStatement e => e.Expression,
            LocalDeclarationStatement { Initializer: { } initializer } => initializer,
            _ => null,
        };

        switch(expression)
        {
            case InvocationExpression invocation:
                return invocation.Arguments;

            case NewExpression creation:
                return creation.Arguments;

            default:
                Assert.Fail($"no call in the last statement of:\n{statement}");
                return [];
        }
    }
}