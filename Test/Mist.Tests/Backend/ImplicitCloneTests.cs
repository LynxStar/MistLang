// Tier 3 (Component): where a clone is inserted and where it must not be. Asserted on the MODEL,
// because the question is whether a copy happens at all -- and an omitted clone reads as correct
// output until something mutates the source and reads the binding.

using Mist.ProgramAnalysis.Rules;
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
        public owned class Config : IClonable<Config>
        {
            public int Timeout;

            public owned Config Clone() { return new Config(); }
        }

        public class Plain
        {
            public int Value;
        }

        public class Sink
        {
            public static void TakesOwned(owned Config c) { }

            public static void TakesLent(borrowed Config c) { }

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

            public static void Split(readonly ref (Config, int) p) { var (a, n) = p; }

            public static void Unpack() { var t = (new Config(), 1); var u = t; var (a, n) = u; }
        }
        """;

    protected override string Preamble { get; } = "owned var origin = new Config();\nborrowed Config shared = origin;";

    [Fact]
    [Trait("Tier", "3")]
    public void ALeaseIsClonedIntoAnOwnedBinding()
    {
        _ = Assert.IsType<CloneExpression>(InitializerOf("owned Config c = shared;"));
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnUntieredBindingOfALeaseIsOnlyAPendingCloneIntoItself()
    {
        var declaration = DeclarationIn("Config c = shared;", extraTypes: "");
        var clone = Assert.IsType<CloneExpression>(declaration.Initializer);

        Assert.Same(declaration.Local, clone.PendingInto);
        Assert.Null(clone.PendingFrom);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnUntieredSourceIsMarkedForTheOwnedBindingToDecide()
    {
        var clone = Assert.IsType<CloneExpression>(InitializerOf("var e = new Config();\nowned var f = e;"));

        Assert.Null(clone.PendingInto);
        Assert.Equal("e", clone.PendingFrom?.Name);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("Sink.TakesOwned(e);")]
    [InlineData("Sink.TakesOwned(e as Config);")]
    [InlineData("Sink.TakesOwned((Config)e);")]
    public void AnUntieredLocalHandedToAnOwnerThroughAnyWrapperIsMarkedForItsTierToDecide(string statement)
    {
        var handed = Assert.IsType<CloneExpression>(OwnershipAnalyzer.Unwrapped(Assert.Single(ArgumentsIn("var e = new Config();\n" + statement))));

        Assert.Equal("e", handed.PendingFrom?.Name);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AWithBindingHandedToAnOwnerIsMarkedForItsTierToDecide()
    {
        var scope = Assert.IsType<WithBlockStatement>(BodyIn("with (var e = new Config()) { Sink.TakesOwned(e); }").Statements[^1]);
        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(scope.Body.Statements)).Expression);

        Assert.Same(scope.Binding, Assert.IsType<CloneExpression>(Assert.Single(call.Arguments)).PendingFrom);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnUntieredLocalInATupleLiteralIsMarkedForItsTierToDecide()
    {
        var literal = Assert.IsType<TupleLiteralExpression>(InitializerOf("var e = new Config();\nvar t = (e, 1);"));

        Assert.Equal("e", Assert.IsType<CloneExpression>(literal.Elements[0]).PendingFrom?.Name);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("Config b;")]
    [InlineData("var (n, b) = (1, new Config());")]
    public void AnUntieredLocalOfAnOwnedTypeInfersItsTier(string statement)
    {
        var body = BodyIn(statement);
        var local = body.Statements[^1] switch
        {
            LocalDeclarationStatement declaration => declaration.Local,
            TupleDeconstructionStatement deconstruction => deconstruction.Targets[1],
            _ => null,
        };

        Assert.True(local?.InfersOwnership);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void TakingApartAReadonlyRefLeaseOfAnOwnedTupleClonesItsOwnedElement()
    {
        var model = BuildModel("", extraTypes: "", extraPreamble: "", out _);
        var sink = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Shop"]);
        var split = Assert.IsType<TupleDeconstructionStatement>(Assert.Single(sink.MethodsList.Single(method => method.Name == "Split").Body!.Statements));
        var literal = Assert.IsType<TupleLiteralExpression>(split.Initializer);

        _ = Assert.IsType<CloneExpression>(literal.Elements[0]);
        Assert.IsNotType<CloneExpression>(literal.Elements[1]);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void TakingApartAnUntieredCopyOfAnOwnedTupleMarksAClonePerOwnedElementForItsTierToDecide()
    {
        var model = BuildModel("", extraTypes: "", extraPreamble: "", out _);
        var sink = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Shop"]);
        var split = Assert.IsType<TupleDeconstructionStatement>(sink.MethodsList.Single(method => method.Name == "Unpack").Body!.Statements[2]);
        var source = Assert.IsType<LocalReferenceExpression>(split.Initializer);
        var literal = Assert.IsType<TupleLiteralExpression>(split.LeaseSplit);

        Assert.Same(source.Local, Assert.IsType<CloneExpression>(literal.Elements[0]).PendingFrom);
        Assert.IsNotType<CloneExpression>(literal.Elements[1]);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("owned Config c = new Config();")]
    [InlineData("owned Config c = shared.Clone();")]
    [InlineData("owned Config c = Sink.Produce();")]
    [InlineData("owned Config a = shared;\nowned Config c = a;")]
    public void AnOwnedSourceIsNotClonedAgain(string statements)
    {
        var declaration = DeclarationIn(statements, extraTypes: "");

        Assert.IsNotType<CloneExpression>(declaration.Initializer);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("Sink.TakesOwned(shared);")]
    [InlineData("var v = new Vault(shared);")]
    public void AnOwnedParameterClonesItsArgument(string statement)
    {
        Assert.Contains(ArgumentsIn(statement), argument => argument is CloneExpression);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ABorrowedParameterDoesNot()
    {
        Assert.DoesNotContain(
            ArgumentsIn("Sink.TakesLent(shared);"), argument => argument is CloneExpression);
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
    public void AnUntieredReadOfAnOwnedHoldersFieldIsOnlyAPendingClone()
    {
        var declaration = DeclarationIn("owned var k = new Keeper();\nGear read = k.Held;", extraTypes: "");

        Assert.Same(declaration.Local, Assert.IsType<CloneExpression>(declaration.Initializer).PendingInto);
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