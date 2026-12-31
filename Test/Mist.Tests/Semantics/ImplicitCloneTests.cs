using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ImplicitCloneTests
{
    private readonly BindingFragments fragments = new();
    private readonly ClassType config = HandBuiltModel.Class("Config");

    public ImplicitCloneTests()
    {
        fragments.Register(config);
        _ = CallFragments.Constructor(config);
        var clone = new Method("Clone", config, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = config };
        config.MethodsList.Add(clone);

        var keeper = HandBuiltModel.Class("Keeper");
        fragments.Register(keeper);
        _ = CallFragments.Constructor(keeper);
        keeper.FieldsList.Add(Field(keeper, "Held", OwnershipKind.Owned));
        keeper.FieldsList.Add(Field(keeper, "Plain", OwnershipKind.Unrestricted));

        var sink = HandBuiltModel.Class("Sink");
        fragments.Register(sink);
        var produce = new Method("Produce", config, [], DeclarationFragments.Public with { IsStatic = true, IsOwned = true }) { DeclaringType = sink };
        sink.MethodsList.Add(produce);

        _ = fragments.Local("shared", config);
    }

    [Theory]
    [InlineData("var k = new Keeper();\nk.Held = shared;")]
    [InlineData("owned Config c = new Config();\nc = shared;")]
    public void ANonOwnedSourceIsClonedWhenAssignedToAnOwnedSlot(string statements)
    {
        _ = Assert.IsType<CloneExpression>(LastAssignmentIn(statements).Value);
    }

    [Theory]
    [InlineData("var k = new Keeper();\nk.Plain = shared;")]
    [InlineData("var k = new Keeper();\nk.Held = shared.Clone();")]
    [InlineData("var k = new Keeper();\nk.Held = Sink.Produce();")]
    [InlineData("var k = new Keeper();\nk.Held = new Config();")]
    public void AnAssignmentNeedingNoCloneIsLeftAlone(string statements)
    {
        Assert.IsNotType<CloneExpression>(LastAssignmentIn(statements).Value);
    }

    [Fact]
    public void AnOwnedInitializerEntryClonesItsValue()
    {
        var creation = Assert.IsType<NewExpression>(InitializerOf("var k = new Keeper { Held = shared };"));

        _ = Assert.IsType<CloneExpression>(Assert.Single(creation.Initializer).Value);
    }

    [Fact]
    public void AnOwnedFieldInitializerClonesASharedSource()
    {
        var seeded = new ClassType("Seeded", "Probe", fragments.Types, null, null);
        var source = Field(seeded, "Source", OwnershipKind.Unrestricted, isStatic: true);
        var seed = Field(seeded, "Seed", OwnershipKind.Owned);
        seed.Initializer = new UnresolvedExpression(ParsedSyntax.Expression("Source"));
        seeded.FieldsList.AddRange([source, seed]);

        MemberBinder.BindAll([seeded], fragments.Builder);

        Assert.Empty(fragments.Errors());
        _ = Assert.IsType<CloneExpression>(seed.Initializer);
    }

    [Theory]
    [InlineData("var k = new Keeper();\nConfig read = k.Held;", true)]
    [InlineData("owned var k = new Keeper();\nConfig read = k.Held;", false)]
    public void AnOwnedFieldReadThroughAHolder_IsClonedOnlyWhereTheHolderIsShared(string statements, bool cloned)
    {
        Assert.Equal(cloned, InitializerOf(statements) is CloneExpression);
    }

    private Field Field(ConcreteType owner, string name, OwnershipKind ownership, bool isStatic = false)
    {
        return new Field(name, config, ownership, DeclarationFragments.Public with { IsStatic = isStatic }) { DeclaringType = owner };
    }

    private AssignmentExpression LastAssignmentIn(string statements)
    {
        var statement = Assert.IsType<ExpressionStatement>(Bind(statements).Statements.Last());
        return Assert.IsType<AssignmentExpression>(statement.Expression);
    }

    private Expression InitializerOf(string statements)
    {
        var declaration = Assert.IsType<LocalDeclarationStatement>(Bind(statements).Statements.Last());
        return Assert.IsAssignableFrom<Expression>(declaration.Initializer);
    }

    private Block Bind(string statements)
    {
        var body = fragments.BindStatements(statements);

        Assert.Empty(fragments.Errors());
        return body;
    }
}