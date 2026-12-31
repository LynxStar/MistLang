using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TargetTypedNewTests
{
    private const string NoTargetId = "MIST0378";
    private const string NotConstructibleId = "MIST0380";

    private readonly BindingFragments binding = new();

    private readonly ClassType point;

    private ClassType Integer => binding.Built.Type("Int32");

    private ClassType Text => binding.Built.Type("String");

    public TargetTypedNewTests()
    {
        point = DeclareClass("Point");
        _ = CallFragments.Constructor(point, Integer);
        point.FieldsList.Add(new Field("X", Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = point });

        var tag = DeclareClass("Tag");
        _ = CallFragments.Constructor(tag, Integer);
        _ = CallFragments.Constructor(tag, Text);
        _ = CallFragments.Constructor(tag, Integer, Integer);

        var holder = DeclareClass("Holder");
        _ = CallFragments.Constructor(holder, tag);

        var sink = DeclareClass("Sink");
        StaticMethod(sink, "Take", point);
        StaticMethod(sink, "Wide", point);
        StaticMethod(sink, "Wide", tag);
    }

    [Fact]
    public void AnExplicitlyTypedLocal_SuppliesTheTarget()
    {
        var creation = SingleNew("Point made = new(1);");

        Assert.Same(point, creation.Type);
    }

    [Fact]
    public void AnAssignmentToAnExistingLocal_SuppliesTheTarget()
    {
        _ = binding.Local("first", point);

        var statement = Assert.IsType<ExpressionStatement>(binding.BindStatement("first = new(2);"));
        var assignment = Assert.IsType<AssignmentExpression>(statement.Expression);
        var creation = Assert.IsType<NewExpression>(assignment.Value);

        Assert.Same(point, creation.Type);
    }

    [Fact]
    public void AReturnStatement_SuppliesTheTarget()
    {
        var context = new BindingContext(new BodyScope(binding.Scope), point);

        var returned = Assert.IsType<ReturnStatement>(StatementBinder.BindStatement(ParsedSyntax.Statement("return new(3);"), context, binding.Builder));
        var creation = Assert.IsType<NewExpression>(returned.Value);

        Assert.Same(point, creation.Type);
    }

    [Fact]
    public void AFieldInitializer_SuppliesTheTarget()
    {
        var box = DeclareClass("Box");
        var origin = new Field("Origin", point, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = box,
            Initializer = new UnresolvedExpression(ParsedSyntax.Expression("new(4)")),
        };

        var creation = Assert.IsType<NewExpression>(BodyBinder.BindInitializer(origin.Initializer, origin.Type, box.Scope, binding.Builder));

        Assert.Same(point, creation.Type);
    }

    [Fact]
    public void AParameterAtAnArgumentPosition_SuppliesTheTarget()
    {
        var invocation = Assert.IsType<InvocationExpression>(binding.BindPostfix("Sink.Take(new(5))"));
        var creation = Assert.IsType<NewExpression>(Assert.Single(invocation.Arguments));

        Assert.Same(point, creation.Type);
    }

    [Fact]
    public void AConstructedGeneric_SuppliesTheTarget()
    {
        var pair = DeclareClass("Pair<>");
        var t = new TypeParameter("T", 0, pair.Scope, pair);
        pair.TypeParametersList.Add(t);
        _ = CallFragments.Constructor(pair, t, t);

        var creation = SingleNew("Pair<int> paired = new(1, 2);");

        Assert.Equal("Probe.Pair<Int32>", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void ANestedTargetTypedNew_TakesTheParameterTypeNotTheOuterTarget()
    {
        var outer = SingleNew("Holder held = new(new(6));");
        var inner = Assert.IsType<NewExpression>(Assert.Single(outer.Arguments));

        Assert.Equal("Probe.Holder", outer.Type.FullyQualifiedName);
        Assert.Equal("Probe.Tag", inner.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("Tag t = new(7);", "Standard.Int32")]
    [InlineData("Tag t = new(\"seven\");", "Standard.String")]
    public void TheConstructorIsSelectedByArgumentType(string statement, string expectedParameterType)
    {
        var creation = SingleNew(statement);

        Assert.NotNull(creation.Constructor);
        var parameter = Assert.Single(creation.Constructor.ParametersList);
        Assert.Equal(expectedParameterType, parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void TheConstructorIsSelectedByArity()
    {
        var creation = SingleNew("Tag t = new(1, 2);");

        Assert.NotNull(creation.Constructor);
        Assert.Equal(2, creation.Constructor.ParametersList.Count);
    }

    [Theory]
    [InlineData("var loose = new(1);", NoTargetId)]
    [InlineData("var wide = Sink.Wide(new(1));", "MIST0386")]
    public void AnUnsettledConstruction_ReportsTheOwningFailure(string statement, string diagnosticId)
    {
        _ = binding.BindStatement(statement);

        _ = Assert.Single(binding.Errors(diagnosticId));
        _ = Assert.Single(binding.Errors());
    }

    [Fact]
    public void ATargetNothingCanConstruct_IsRefused()
    {
        var scope = new MethodScope(binding.Types) { IsStatic = true };
        scope.DeclareType("T", new TypeParameter("T", 0, scope, null));

        _ = StatementBinder.BindStatement(ParsedSyntax.Statement("T made = new();"), new BindingContext(new BodyScope(scope), null), binding.Builder);

        var reported = Assert.Single(binding.Errors(NotConstructibleId));
        Assert.Contains("T", reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new Either(5)", "int | string")]
    [InlineData("new Pair(1, \"a\")", "(int, string)")]
    [InlineData("new Either<int>(5)", "int | string")]
    [InlineData("new Small(200 + 100)", "byte | void")]
    public void ANamedCreationOfAnAliasOfAShape_IsRefused(string creation, string shown)
    {
        var interner = binding.Built.Interner;
        _ = Alias("Either", "type Either = int | string;", interner.GetOrCreateUnionType([Integer, Text]));
        _ = Alias("Pair", "type Pair = (int, string);", interner.GetOrCreateTupleType([Integer, Text]));
        var generic = Alias("Either<>", "type Either<T> = T | string;", ErrorType.Instance);
        var t = new TypeParameter("T", 0, generic.Scope, generic);
        generic.TypeParametersList.Add(t);
        generic.AliasedType = interner.GetOrCreateUnionType([t, Text]);
        _ = Alias("Small", "type Small = byte?;", Optional(binding.Built.Type("Byte")));

        _ = binding.BindStatement($"var made = {creation};");

        var reported = Assert.Single(binding.Errors());
        Assert.Equal(NotConstructibleId, reported.Number.Value);
        Assert.Contains($"'{shown}'", reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Point made = new(1);")]
    [InlineData("Tag t = new(1, 2);")]
    [InlineData("Holder held = new(new(6));")]
    [InlineData("var taken = Sink.Take(new(5));")]
    [InlineData("var made = new Spot(1);")]
    [InlineData("var made = new Maybe(1);")]
    [InlineData("var made = new Small(2 + 3);")]
    [InlineData("var made = new Small(new Point(1).X switch { 1 => 5, _ => 2 + 3 });")]
    [InlineData("var made = new Pair((2 + 3, 1));")]
    public void AWellFormedTargetTypedNew_IsNotRefused(string statement)
    {
        var small = binding.Built.Type("Byte");
        var tuple = binding.Built.Interner.GetOrCreateTupleType([small, Integer]);
        _ = Alias("Spot", "type Spot = Point;", point);
        _ = Alias("Maybe", "type Maybe = int?;", Optional(Integer));
        _ = Alias("Small", "type Small = byte?;", Optional(small));
        _ = Alias("Pair", "type Pair = (byte, int) | void;", Optional(tuple));

        _ = binding.BindStatement(statement);

        Assert.Empty(binding.Errors());
    }

    private ClassType DeclareClass(string name)
    {
        var type = new ClassType(name, "Probe", binding.Types, null, null);
        binding.Register(type);
        return type;
    }

    private void StaticMethod(ClassType owner, string name, IMistType parameter)
    {
        owner.MethodsList.Add(new Method(name, Integer, [new Parameter("value", parameter)], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = true },
        });
    }

    private TypeAlias Alias(string name, string declaration, IMistType aliased)
    {
        var alias = new TypeAlias(name, "Probe", binding.Types, null,
            ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeAliasDeclaration))
        {
            AliasedType = aliased,
            Modifiers = DeclarationFragments.Public,
        };
        binding.Register(alias);
        return alias;
    }

    private IMistType Optional(IMistType value)
    {
        return binding.Built.Interner.GetOrCreateUnionType([value, binding.Built.Type("Void")]);
    }

    private NewExpression SingleNew(string statement)
    {
        var local = Assert.IsType<LocalDeclarationStatement>(binding.BindStatement(statement));
        return Assert.IsType<NewExpression>(local.Initializer);
    }
}