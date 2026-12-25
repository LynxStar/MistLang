using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ImplicitConstructorArgumentBindingTests
{
    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("static-constructor")]
    [InlineData("clone")]
    public void ArgumentsToASourceTypeDeclaringNoInstanceConstructor_AreRefusedAtTheSource(string shape)
    {
        var f = new BindingFragments();
        _ = Bag(f, shape);
        _ = f.Local("value", f.Built.Type("Int32"));

        var error = Assert.IsType<ErrorExpression>(Construct(f, Value("value")));

        Assert.True(error.IsReported);
        Assert.Null(Assert.IsType<NewExpression>(Assert.Single(error.Children)).Constructor);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0385", diagnostic.Number.Value);
        Assert.Equal("There is no overload of constructor 'Bag' accepting 1 argument(s). Declared arities: 0.", diagnostic.Message);
        Assert.Equal(41, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("static-constructor")]
    public void AnEmptyArgumentList_SelectsTheImplicitParameterlessConstructor(string shape)
    {
        var f = new BindingFragments();
        _ = Bag(f, shape);

        var creation = Assert.IsType<NewExpression>(Construct(f));

        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("ambient")]
    [InlineData("intrinsic")]
    [InlineData("ambient-clone")]
    public void ArgumentsToATypeWhoseConstructorsTheModelMayNotList_AreLeftToTheTarget(string shape)
    {
        var f = new BindingFragments();
        _ = Bag(f, shape);
        _ = f.Local("value", f.Built.Type("Int32"));

        var creation = Assert.IsType<NewExpression>(Construct(f, Value("value")));

        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnArgumentThatAlreadyFailed_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        _ = Bag(f, "class");
        _ = f.Local("broken", f.Built.Type("Int32"), failed: true);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Value("broken")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnObjectInitializerBesideTheArguments_AddsNoSecondComplaint()
    {
        var f = new BindingFragments();
        var bag = Bag(f, "class");
        bag.FieldsList.Add(new Field("Size", f.Built.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = bag });
        _ = f.Local("value", f.Built.Type("Int32"));
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("Bag");
        creation.Arguments = BindingFragments.Arguments(Value("value"));
        var assignment = BindingFragments.At<NamedPropertyAssignmentPropertyAssignmentNode>(50);
        assignment.Name = BindingFragments.Token("Size");
        assignment.Value = Value("value");
        creation.Initializer = new PropertyInitializerBlockNode { Assignments = new PropertyAssignmentListNode { PropertyAssignment = assignment } };

        _ = Assert.IsType<ErrorExpression>(f.Bind(creation));

        Assert.Equal("MIST0385", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ATargetTypedConstruction_IsRefusedTheSameWay()
    {
        var f = new BindingFragments();
        var bag = Bag(f, "class");
        _ = f.Local("value", f.Built.Type("Int32"));
        var creation = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40);
        creation.Arguments = BindingFragments.Arguments(Value("value"));

        ErrorExpression error;
        using(f.Binding.PushTargetType(bag))
        {
            error = Assert.IsType<ErrorExpression>(f.Bind(creation));
        }

        Assert.True(error.IsReported);
        Assert.Equal("MIST0385", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("String", true, "MIST0385")]
    [InlineData("String", false, "MIST0385")]
    [InlineData("ValueTask<>", true, null)]
    public void AnIntrinsicClassDeclaringNoConstructor_HasNoParameterlessOneExceptAValueTask(string name, bool targetTyped, string? expected)
    {
        var f = new BindingFragments();
        var type = f.Built.Type(name);
        type.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        PrimaryNode creation = targetTyped
            ? BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40)
            : new ObjectCreationExpressionPrimaryNode { Type = BindingFragments.Name(name) };

        Expression bound;
        using(f.Binding.PushTargetType(type))
        {
            bound = f.Bind(creation);
        }

        Assert.Equal(expected is null, bound is NewExpression);
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("Int32", "MIST0390")]
    [InlineData("String, Int32", "MIST0390")]
    [InlineData("Int32, Int32, Int32, Int32", "MIST0385")]
    [InlineData("Char, Int32", null)]
    [InlineData("Char[]", null)]
    [InlineData("String", null)]
    public void ArgumentsToAnIntrinsicDeclaringNoConstructor_AreJudgedAgainstItsRuntimeOnes(string given, string? expected)
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        text.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        f.Register(f.Built.Type("Array<,>"));
        var letter = f.Built.Type("Char");
        var letters = f.Builder.Resolver.ConstructArray(letter, length: null);
        var span = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("ReadOnlySpan<,>"), [letter, UnknownType.Instance]);
        text.RuntimeConstructors = new(() => [Runtime(text, letter, f.Built.Type("Int32")), Runtime(text, letters), Runtime(text, span)]);
        var types = given.Split(", ");
        for(var i = 0; i < types.Length; i++)
        {
            _ = f.Local($"value{i}", types[i] == "Char[]" ? letters : f.Built.Type(types[i]));
        }

        var creation = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40);
        creation.Arguments = BindingFragments.Arguments([.. types.Select((_, i) => Value($"value{i}"))]);

        Expression bound;
        using(f.Binding.PushTargetType(text))
        {
            bound = f.Bind(creation);
        }

        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
        Assert.Equal(expected is null, bound is NewExpression { Constructor: null });
    }

    [Theory]
    [InlineData("number, number", "MIST0390")]
    [InlineData("text, text", "MIST0390")]
    [InlineData("from unknown, number", null)]
    [InlineData("from unknown to cat, number", null)]
    [InlineData("from text, number", "MIST0390")]
    [InlineData("from unknown, number, text", "MIST0390")]
    [InlineData("to cat", null)]
    [InlineData("optional to cat", null)]
    [InlineData("to number", "MIST0390")]
    [InlineData("=> cat", null)]
    [InlineData("=> number", "MIST0390")]
    [InlineData("=> new Cat(), number, number, number", null)]
    [InlineData("=> cat, number, number, number", "MIST0390")]
    public void AnArgumentARuntimeConstructorTakesByACSharpConversionOfItsOwn_IsNotRefused(string given, string? expected)
    {
        var f = new BindingFragments();
        var (number, text, unit) = (f.Built.Type("Int32"), f.Built.Type("String"), f.Built.Type("Void"));
        var animal = HandBuiltModel.Class("Animal");
        var cat = HandBuiltModel.Class("Cat", animal);
        f.Register(cat);
        var root = new ClassType("Object", "System", new Scope(null), null, null);
        var work = f.Built.Type("Work");
        work.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        work.RuntimeConstructors = new(() =>
        [
            Runtime(work, new FunctionType([], animal)),
            Runtime(work, new FunctionType([root], animal), root),
            Runtime(work, new FunctionType([root], animal), root, f.Built.Type("Boolean")),
            Runtime(work, new FunctionType([number], animal)),
            Runtime(work, new FunctionType([number], unit), number, number, number),
        ]);
        var toCat = new FunctionType([], cat);
        _ = f.Local("number", number);
        _ = f.Local("text", text);
        _ = f.Local("cat", cat);
        _ = f.Local("from unknown", new FunctionType([UnknownType.Instance], animal));
        _ = f.Local("from unknown to cat", new FunctionType([UnknownType.Instance], cat));
        _ = f.Local("from text", new FunctionType([text], animal));
        _ = f.Local("to cat", toCat);
        _ = f.Local("optional to cat", f.Built.Interner.GetOrCreateUnionType([toCat, unit]));
        _ = f.Local("to number", new FunctionType([], number));
        var construction = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        construction.Type = BindingFragments.Name("Cat");
        var creation = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40);
        creation.Arguments = BindingFragments.Arguments([.. given.Split(", ").Select(written => written switch
        {
            "=> new Cat()" => lambda(BindingFragments.Expression(construction)),
            ['=', '>', ' ', .. var name] => lambda(Value(name)),
            _ => Value(written),
        })]);

        Expression bound;
        using(f.Binding.PushTargetType(work))
        {
            bound = f.Bind(creation);
        }

        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
        Assert.Equal(expected is null, bound is NewExpression { Constructor: null });

        static ExpressionNode lambda(ExpressionNode result)
        {
            return new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(result, "Int32") };
        }
    }

    [Theory]
    [InlineData("Int32", false, "MIST0385")]
    [InlineData("Boolean", false, "MIST0385")]
    [InlineData("Decimal", false, null)]
    [InlineData("String", false, null)]
    [InlineData("Int32", true, null)]
    public void ArgumentsToAScalar_AreRefusedUnlessANewtypeWrapsIt(string name, bool wrapped, string? expected)
    {
        var f = new BindingFragments();
        var type = f.Built.Type(name);
        type.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        _ = f.Local("value", f.Built.Type("Int32"));

        var (_, choice) = ExpressionBinder.BindConstructorCall(
            wrapped ? HandBuiltModel.Newtype("Wrapped", type) : type,
            BindingFragments.Arguments(Value("value")), BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40), f.Binding, f.Builder);

        Assert.Equal(expected is not null, choice.FailureExpression is not null);
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("Int32", true, "MIST0385")]
    [InlineData("Int32", false, null)]
    [InlineData("Decimal", true, null)]
    [InlineData("String", true, null)]
    public void ArgumentsToARefinedScalar_AreRefusedAsToTheScalar(string name, bool argued, string? expected)
    {
        var f = new BindingFragments();
        var scalar = new StructType(name, "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true } };
        var refined = new RefinedType(new RefinedType(scalar, HandBuiltModel.Node(), "Positive"), HandBuiltModel.Node(), "Small");
        _ = f.Local("value", f.Built.Type("Int32"));

        var (_, choice) = ExpressionBinder.BindConstructorCall(
            refined, argued ? BindingFragments.Arguments(Value("value")) : null, BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40), f.Binding, f.Builder);

        Assert.Equal(expected is not null, choice.FailureExpression is not null);
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
    }

    [Fact]
    public void AConstructorNamedThroughAConstructedBaseUsesItsEnclosingArgument()
    {
        var f = new BindingFragments();
        var top = HandBuiltModel.Class("Base<>");
        var parameter = DeclarationFragments.Parameter(top, top.Scope, "T");
        var point = new StructType("Point", "Probe", top.Scope, top, declarationNode: null);
        top.NestedTypes.Add(point);
        point.ConstructorsList.Add(new Constructor("Point", point, [new Parameter("x", parameter)], DeclarationFragments.Public)
        {
            DeclaringType = point,
        });
        var integer = f.Built.Type("Int32");
        var derived = HandBuiltModel.Class("Derived");
        derived.BaseType = f.Built.Interner.GetOrCreateConstructedType(top, [integer]);
        var body = new BodyScope(derived.Scope);
        body.DeclareLocal(new LocalVariable("value", integer), BindingFragments.At<IdentifierExpressionPrimaryNode>(), f.Diagnostics);
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
        creation.Type = BindingFragments.Name("Point");
        creation.Arguments = BindingFragments.Arguments(Value("value"));

        var bound = Assert.IsType<NewExpression>(ExpressionBinder.BindPrimary(creation, new BindingContext(body, null), f.Builder));

        Assert.Same(Assert.Single(point.ConstructorsList), bound.Constructor);
        Assert.Same(derived.BaseType, Assert.IsType<ConstructedType>(bound.Type).Enclosing);
        Assert.Same(integer, Assert.Single(bound.ParameterTypes!));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static Constructor Runtime(ConcreteType owner, params IMistType[] parameters)
    {
        return new Constructor(owner.Name, owner, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], DeclarationFragments.Public)
        {
            DeclaringType = owner,
        };
    }

    private static ConcreteType Bag(BindingFragments f, string shape)
    {
        ConcreteType bag = shape == "struct" ? HandBuiltModel.Struct("Bag") : HandBuiltModel.Class("Bag");

        switch(shape)
        {
            case "static-constructor":
                bag.ConstructorsList.Add(new Constructor("Bag", bag, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = bag });
                break;

            case "ambient":
                bag.Assembly = MistAssembly.Ambient;
                break;

            case "intrinsic":
                bag.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
                break;

            case "clone":
                bag.CloneSource = HandBuiltModel.Class("Source");
                break;

            case "ambient-clone":
                bag.CloneSource = HandBuiltModel.Class("Source");
                bag.CloneSource.Assembly = MistAssembly.Ambient;
                break;
        }

        f.Register(bag);
        return bag;
    }

    private static ExpressionNode Value(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }

    private static Expression Construct(BindingFragments f, params ExpressionNode[] arguments)
    {
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("Bag");
        creation.Arguments = BindingFragments.Arguments(arguments);
        return f.Bind(creation);
    }
}