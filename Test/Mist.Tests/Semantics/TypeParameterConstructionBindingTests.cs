using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionBindingTests
{
    [Theory]
    [InlineData("none", "", "none")]
    [InlineData("class", "", "none")]
    [InlineData("none", "String", "none")]
    [InlineData("new()", "String", "new()")]
    [InlineData("new(Int32)", "", "new(int)")]
    [InlineData("new(Int32)", "String", "new(int)")]
    [InlineData("new(Int32)", "Int32,Int32", "new(int)")]
    [InlineData("new() new(Int32) new(Boolean)", "String", "new(), new(int), new(bool)")]
    [InlineData("struct", "Int32", "new()")]
    [InlineData("struct new(Int32)", "String", "new(), new(int)")]
    public void AConstructionNoConstraintPromises_IsRefusedAtTheExpression(string constraints, string arguments, string available)
    {
        var f = new BindingFragments();
        _ = Parameter(f, constraints);

        var error = Assert.IsType<ErrorExpression>(Construct(f, arguments));

        Assert.True(error.IsReported);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0688", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.StartsWith("No constructor constraint on type parameter 'T' matches arguments '(", diagnostic.Message, StringComparison.Ordinal);
        Assert.EndsWith($"Available constructor constraints: {available}.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new()", "")]
    [InlineData("class new()", "")]
    [InlineData("struct", "")]
    [InlineData("stampable", "")]
    [InlineData("new(Int32)", "Int32")]
    [InlineData("new(Int64)", "Int32")]
    [InlineData("new(String) new(Int64)", "Int32")]
    [InlineData("new(Int32) new(Int32,String)", "Int32,String")]
    public void AConstructionAConstraintPromises_IsAdmittedNamingNoConstructor(string constraints, string arguments)
    {
        var f = new BindingFragments();
        var parameter = Parameter(f, constraints);

        var creation = Assert.IsType<NewExpression>(Construct(f, arguments));

        Assert.Same(parameter, creation.Type);
        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnIntegerLiteralThatFitsTheSignature_IsAdmitted()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new(Byte)");

        _ = Assert.IsType<NewExpression>(Construct(f, Number("5")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("lambda", "long function", "func<int, long>")]
    [InlineData("lambda", "void function", "func<int, void>")]
    [InlineData("lambda", "long function|long", "func<int, long>")]
    [InlineData("array", "animal array", "Animal[1]")]
    [InlineData("array", "string|animal array", "Animal[1]")]
    [InlineData("array", "root array|animal array", "Animal[1]")]
    [InlineData("switch", "byte", "byte")]
    [InlineData("tuple", "tuple", "(Animal[], int)")]
    public void AnArgumentThatFitsOnlyWhenTargeted_IsBoundAgainstTheSignatureThatTakesIt(string argument, string signatures, string type)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targeted(argument, "cat")));

        Assert.Equal(type, TypeDisplay.Mist(Assert.Single(creation.Arguments).Type));
        Assert.Null(creation.Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("lambda", "text function")]
    [InlineData("lambda", "long")]
    [InlineData("array", "animal array")]
    [InlineData("array", "byte array|animal array")]
    [InlineData("tuple", "tuple")]
    [InlineData("switch", "string")]
    public void AnArgumentWhosePartsDoNotFitTheTarget_IsRefusedAtTheExpression(string argument, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targeted(argument, "text")));

        Assert.Equal("MIST0688", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ASwitchArmOutsideTheTargetsRange_IsRefusedAtTheExpression()
    {
        var f = new BindingFragments();
        Declare(f, "byte");

        _ = Assert.IsType<ErrorExpression>(Construct(f, Selection("1", "300")));

        Assert.Equal("MIST0688", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("array lambda", "animal array function|void function", "func<int, Animal[]>")]
    [InlineData("array lambda", "void function|animal array function", "func<int, Animal[]>")]
    [InlineData("tuple", "tuple|root tuple", "(Animal[], int)")]
    [InlineData("array,lambda", "animal array,void function|animal array,long function", "Animal[1];func<int, long>")]
    [InlineData("array,switch", "animal array,byte|animal array,sbyte", "Animal[1];sbyte")]
    [InlineData("array,switch", "animal array,byte|animal array,int", "Animal[1];int")]
    [InlineData("array,cat", "animal array,pet|root array,fur", "Animal[1];Cat")]
    [InlineData("array,cat", "animal array,animal|pet array,root", "Animal[1];Cat")]
    [InlineData("array", "animal array|animal array", "Animal[1]")]
    [InlineData("array,switch", "animal array,optional byte|animal array,optional sbyte", "Animal[1];sbyte | void")]
    [InlineData("array,switch", "animal array,optional byte|animal array,sbyte", "Animal[1];sbyte")]
    [InlineData("array,number lambda", "animal array,optional ulong function|animal array,optional long function", "Animal[1];func<int, long | void>")]
    public void AnArrayBesideSeveralFittingSignatures_IsBoundAgainstTheOneCSharpPrefers(string arguments, string signatures, string types)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targets(arguments)));

        Assert.Equal(types, string.Join(';', creation.Arguments.Select(argument => TypeDisplay.Mist(argument.Type))));
        Assert.True(creation.IsLeftToCSharp);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("number,lambda", "byte,long function|long,long function", "int;func<int, long>")]
    [InlineData("number,lambda", "long,long function|byte,long function", "int;func<int, long>")]
    [InlineData("negative,lambda", "sbyte,long function|long,long function", "int;func<int, long>")]
    [InlineData("long number,lambda", "ulong,long function|double,long function", "long;func<int, long>")]
    [InlineData("number,lambda", "optional byte,long function|optional long,long function", "int;func<int, long>")]
    [InlineData("number tuple,lambda", "byte pair,long function|long pair,long function", "(int, int);func<int, long>")]
    public void ALiteralBesideAnArgumentBoundAgain_KeepsItsTypeAndLeavesTheChoiceToCSharp(string arguments, string signatures, string types)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targets(arguments)));

        Assert.True(creation.IsLeftToCSharp);
        Assert.Equal(types, string.Join(';', creation.Arguments.Select(argument => TypeDisplay.Mist(argument.Type))));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("list,lambda", "read list,long function|sequence,long function", "List;func<int, long>")]
    [InlineData("list,lambda", "read list,long function|sequence,void function", "List;func<int, int>")]
    [InlineData("list,lambda", "sequence,void function|read list,long function", "List;func<int, int>")]
    [InlineData("array,lambda", "read list,void function|animal array,long function", "Cat[1];func<int, int>")]
    [InlineData("array variable,lambda", "animal array,long function|object,void function", "Cat[];func<int, int>")]
    [InlineData("sum,lambda", "byte,long function|long,void function", "int;func<int, int>")]
    [InlineData("default,lambda", "byte,long function|long,void function", "int;func<int, int>")]
    [InlineData("array variable,lambda", "array bag,long function|object,void function", "Cat[];func<int, int>")]
    [InlineData("array variable,lambda", "optional array bag,long function|object,void function", "Cat[];func<int, int>")]
    [InlineData("sum,lambda", "byte bag,long function|object,void function", "int;func<int, int>")]
    public void AConstraintOnlyCSharpCanTellTakesTheArguments_CountsAgainstTheProvenOne(string arguments, string signatures, string types)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targets(arguments)));

        Assert.True(creation.IsLeftToCSharp);
        Assert.Equal(types, string.Join(';', creation.Arguments.Select(argument => TypeDisplay.Mist(argument.Type))));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("list,lambda", "string,void function|sequence,long function")]
    [InlineData("cat,lambda", "read list,void function|animal,long function")]
    [InlineData("list,lambda", "array bag,void function|sequence,long function")]
    [InlineData("sum,lambda", "byte,void function|int,long function")]
    public void AConstraintThatCannotWin_DoesNotCountAgainstTheProvenOne(string arguments, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        var creation = Assert.IsType<NewExpression>(Construct(f, Targets(arguments)));

        Assert.Equal("func<int, long>", TypeDisplay.Mist(creation.Arguments[1].Type));
    }

    [Fact]
    public void AConstructionWhoseArgumentsFitAsTheyStand_IsNotLeftToCSharp()
    {
        var f = new BindingFragments();
        Declare(f, "long");

        Assert.False(Assert.IsType<NewExpression>(Construct(f, Targets("number"))).IsLeftToCSharp);
    }

    [Theory]
    [InlineData("list", "read list")]
    [InlineData("default", "byte")]
    [InlineData("array variable", "array bag")]
    public void AnArgumentOnlyCSharpCanTellTheSoleConstraintTakes_IsRefusedAtTheExpression(string argument, string signature)
    {
        var f = new BindingFragments();
        Declare(f, signature);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(argument)));

        Assert.Equal("MIST0688", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("array", "animal array|pet array")]
    [InlineData("array,cat", "animal array,pet|animal array,fur")]
    [InlineData("array,cat", "animal array,root|root array,cat")]
    [InlineData("array lambda", "animal array function|pet array function")]
    [InlineData("tuple", "tuple|signed tuple")]
    public void AnArrayNoSignatureTakesBetterThanAnother_IsRefusedAtTheExpression(string arguments, string signatures)
    {
        var f = new BindingFragments();
        Declare(f, signatures);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Targets(arguments)));

        Assert.Equal("MIST0688", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnArgumentThatAlreadyFailed_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        _ = Parameter(f, "new()");
        _ = f.Local("broken", f.Built.Type("Int32"), failed: true);

        _ = Assert.IsType<ErrorExpression>(Construct(f, Value("broken")));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AClauseAlreadyRefusedAtItsDeclaration_OwnsTheOnlyComplaint()
    {
        var f = new BindingFragments();
        Parameter(f, "none").HasInvalidConstraints = true;

        _ = Assert.IsType<NewExpression>(Construct(f, ""));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static void Declare(BindingFragments f, string signatures)
    {
        var interner = f.Built.Interner;
        var int32 = f.Built.Type("Int32");
        var root = HandBuiltModel.Class("Root");
        var animal = HandBuiltModel.Class("Animal", root);
        var pet = new AbstractType("Pet", "Probe", new Scope(null), null, null);
        var cat = HandBuiltModel.Class("Cat", animal);
        var fur = new AbstractType("Fur", "Probe", new Scope(null), null, null);
        cat.BaseAbstractTypes.AddRange([pet, fur]);
        _ = f.Local("cat", cat);
        _ = f.Local("text", f.Built.Type("String"));
        f.Built.Type("Int32").OperatorsList.Add(new Operator(OperatorKind.Plus, int32, [new Parameter("left", int32), new Parameter("right", int32)],
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsIntrinsic = true }));

        var sequence = new AbstractType("Sequence", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var readList = new AbstractType("ReadList", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        readList.BaseAbstractTypes.Add(sequence);
        var list = new ClassType("List", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        list.BaseAbstractTypes.Add(sequence);
        _ = f.Local("list", list);

        var array = new ClassType(WellKnownTypes.Array.Name, WellKnownTypes.Array.Namespace, new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
        };
        array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true });
        _ = f.Built.Model.RegisterType(array);
        _ = f.Local("array variable", f.Builder.Resolver.ConstructArray(cat, null));

        Parameter(f, "none").ConstraintsList.AddRange(signatures.Split('|').Select(signature => new ConstructorConstraint([.. signature.Split(',').Select(type => type switch
        {
            "animal array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(animal, null)),
            "pet array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(pet, null)),
            "long function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Int64")),
            "void function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Void")),
            "text function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("String")),
            "root array" => f.Builder.Resolver.ConstructArray(root, null),
            "animal array" => f.Builder.Resolver.ConstructArray(animal, null),
            "pet array" => f.Builder.Resolver.ConstructArray(pet, null),
            "byte array" => f.Builder.Resolver.ConstructArray(f.Built.Type("Byte"), null),
            "tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("Byte")]),
            "root tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(root, null), f.Built.Type("Byte")]),
            "signed tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("SByte")]),
            "optional ulong function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("UInt64"))),
            "optional long function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("Int64"))),
            "optional byte" => optional(f.Built.Type("Byte")),
            "optional sbyte" => optional(f.Built.Type("SByte")),
            "optional long" => optional(f.Built.Type("Int64")),
            "optional array bag" => optional(bag(f.Builder.Resolver.ConstructArray(animal, null))),
            "array bag" => bag(f.Builder.Resolver.ConstructArray(animal, null)),
            "byte bag" => bag(f.Built.Type("Byte")),
            "byte pair" => interner.GetOrCreateTupleType([f.Built.Type("Byte"), int32]),
            "long pair" => interner.GetOrCreateTupleType([f.Built.Type("Int64"), int32]),
            "read list" => readList,
            "sequence" => sequence,
            "object" => new ClassType("Object", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            "root" => root,
            "animal" => animal,
            "cat" => cat,
            "pet" => pet,
            "fur" => fur,
            "int" => int32,
            "long" => f.Built.Type("Int64"),
            "byte" => f.Built.Type("Byte"),
            "sbyte" => f.Built.Type("SByte"),
            "ulong" => f.Built.Type("UInt64"),
            "double" => f.Built.Type("Double"),
            _ => f.Built.Type("String"),
        })])));

        IMistType optional(IMistType type)
        {
            return interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
        }

        static ClassType bag(IMistType source)
        {
            var type = HandBuiltModel.Class("Bag");
            type.CastOperatorsList.Add(new CastOperator(type, new Parameter("value", source), isImplicit: true,
                new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }));
            return type;
        }
    }

    private static ExpressionNode[] Targets(string forms)
    {
        return [.. forms.Split(',').Select(form => form is "cat" or "list" or "array variable" ? Value(form) : Targeted(form, "cat"))];
    }

    private static ExpressionNode Targeted(string form, string element)
    {
        var array = BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode { Elements = new ArrayElementListNode { First = Value(element) } });

        return form switch
        {
            "lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value("x"), "Int32") },
            "number lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Number("5"), "Int32") },
            "array lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(array, "Int32") },
            "array" => array,
            "sum" => Sum("1", "2"),
            "number" => Number("5"),
            "long number" => Number("5L"),
            "negative" => BindingFragments.Expression(new NegateUnaryNode { Operand = MistAstGenerator.ExtractUnary(Number("5")) }),
            "default" => BindingFragments.Expression(new DefaultExpressionPrimaryNode { Type = BindingFragments.TypeName("Int32") }),
            "number tuple" => BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
            {
                First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = Number("5") },
                Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = Number("1") },
            }),
            "tuple" => BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
            {
                First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = array },
                Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = Number("3") },
            }),
            _ => Selection("1", "2"),
        };
    }

    private static ExpressionNode Selection(params string[] results)
    {
        var selection = BindingFragments.At<SwitchExpressionSuffixPostfixSuffixNode>(44);
        var arms = results.Select(result => new SwitchArmNode
        {
            Pattern = new PatternNode
            {
                OrPattern = new OrPatternNode
                {
                    Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = new DiscardPatternPrimaryPatternNode() } },
                },
            },
            Result = Number(result),
        }).ToList();
        selection.Arms = new SwitchArmListNode { SwitchArm = arms[0], SwitchArms = [.. arms.Skip(1)] };
        return BindingFragments.Expression(BindingFragments.Identifier("text"), selection);
    }

    private static ExpressionNode Sum(string left, string right)
    {
        var sum = Number(left);
        additiveOf(sum).Group0 = [new AdditiveNodeGroup0 { Operator = BindingFragments.Token("+"), Right = additiveOf(Number(right)).Left }];
        return sum;

        static AdditiveNode additiveOf(ExpressionNode expression)
        {
            return ((RelationalComparisonRelationalNode)expression.AsAssignment().Target.Left.Left.Left.Left).Left;
        }
    }

    private static ExpressionNode Number(string digits)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(digits);
        return BindingFragments.Expression(literal);
    }

    private static TypeParameter Parameter(BindingFragments f, string constraints)
    {
        var parameter = new TypeParameter("T", 0, f.Types, null);

        foreach(var written in constraints.Split(' '))
        {
            if(written.StartsWith("new(", StringComparison.Ordinal))
            {
                parameter.ConstraintsList.Add(new ConstructorConstraint(TypesOf(f, written[4..^1])));
            }
            else if(written != "none")
            {
                parameter.ConstraintsList.Add(new KeywordConstraint(Enum.Parse<TypeParameterConstraintKind>(written, ignoreCase: true)));
            }
        }

        f.Types.DeclareTopLevelType("T", parameter);
        return parameter;
    }

    private static List<IMistType> TypesOf(BindingFragments f, string names)
    {
        return names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => (IMistType)f.Built.Type(name)).ToList();
    }

    private static Expression Construct(BindingFragments f, string argumentTypes)
    {
        var types = TypesOf(f, argumentTypes);

        for(var i = 0; i < types.Count; i++)
        {
            _ = f.Local($"value{i}", types[i]);
        }

        return Construct(f, [.. types.Select((_, i) => Value($"value{i}"))]);
    }

    private static Expression Construct(BindingFragments f, params ExpressionNode[] arguments)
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
}