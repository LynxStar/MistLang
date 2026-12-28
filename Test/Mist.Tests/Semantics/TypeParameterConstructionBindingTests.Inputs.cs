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

public sealed partial class TypeParameterConstructionBindingTests
{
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
        f.Types.DeclareTopLevelType("Cat", cat);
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

        var topmost = new ClassType("Object", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var day = new EnumType("Day", "Clr", f.Types, null, null) { Assembly = MistAssembly.Ambient };
        day.MembersList.Add(new EnumMember("Monday", isDefault: false, value: null));
        f.Types.DeclareTopLevelType("Day", day);

        var array = new ClassType(WellKnownTypes.Array.Name, WellKnownTypes.Array.Namespace, new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
        };
        array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true });
        var items = new AbstractType("Items", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        items.TypeParametersList.Add(new TypeParameter("TItem", 0, items.Scope, items));
        array.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(items, [array.TypeParametersList[0]]));
        _ = f.Built.Model.RegisterType(array);
        _ = f.Local("array variable", f.Builder.Resolver.ConstructArray(cat, null));

        var emitted = EmittedTypes(f, cat, topmost);

        Parameter(f, "none").ConstraintsList.AddRange(signatures.Split('|').Select(signature => new ConstructorConstraint([.. signature.Split(',').Select(type => emitted.TryGetValue(type, out var named) ? named : type switch
        {
            "animal array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(animal, null)),
            "pet array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(pet, null)),
            "long function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Int64")),
            "void function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("Void")),
            "text function" => interner.GetOrCreateFunctionType([int32], f.Built.Type("String")),
            "cat array" => f.Builder.Resolver.ConstructArray(cat, null),
            "cat array function" => interner.GetOrCreateFunctionType([int32], f.Builder.Resolver.ConstructArray(cat, null)),
            "optional cat" => optional(cat),
            "optional string" => optional(f.Built.Type("String")),
            "optional object" => optional(topmost),
            "string or long function" => interner.GetOrCreateUnionType([f.Built.Type("String"), interner.GetOrCreateFunctionType([int32], f.Built.Type("Int64"))]),
            "cat or string function array" => f.Builder.Resolver.ConstructArray(
                interner.GetOrCreateFunctionType([int32], interner.GetOrCreateUnionType([cat, f.Built.Type("String")])), null),
            "regex" => new ClassType(WellKnownTypes.Regex.Name, WellKnownTypes.Regex.Namespace, new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            "cat or string array" => f.Builder.Resolver.ConstructArray(interner.GetOrCreateUnionType([cat, f.Built.Type("String")]), null),
            "root array" => f.Builder.Resolver.ConstructArray(root, null),
            "animal array" => f.Builder.Resolver.ConstructArray(animal, null),
            "pet array" => f.Builder.Resolver.ConstructArray(pet, null),
            "byte array" => f.Builder.Resolver.ConstructArray(f.Built.Type("Byte"), null),
            "int pair array" => pairs(int32),
            "long pair array" => pairs(f.Built.Type("Int64")),
            "ulong pair array" => pairs(f.Built.Type("UInt64")),
            "double pair array" => pairs(f.Built.Type("Double")),
            "long pair array function" => interner.GetOrCreateFunctionType([int32], pairs(f.Built.Type("Int64"))),
            "long pair array tuple" => interner.GetOrCreateTupleType([pairs(f.Built.Type("Int64")), f.Built.Type("Byte")]),
            "double pair array tuple" => interner.GetOrCreateTupleType([pairs(f.Built.Type("Double")), f.Built.Type("Byte")]),
            "tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("Byte")]),
            "root tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(root, null), f.Built.Type("Byte")]),
            "signed tuple" => interner.GetOrCreateTupleType([f.Builder.Resolver.ConstructArray(animal, null), f.Built.Type("SByte")]),
            "optional ulong function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("UInt64"))),
            "optional long function" => interner.GetOrCreateFunctionType([int32], optional(f.Built.Type("Int64"))),
            "optional byte" => optional(f.Built.Type("Byte")),
            "optional sbyte" => optional(f.Built.Type("SByte")),
            "optional long" => optional(f.Built.Type("Int64")),
            "cat items" => interner.GetOrCreateConstructedType(items, [cat]),
            "optional array bag" => optional(bag(f.Builder.Resolver.ConstructArray(animal, null))),
            "array bag" => bag(f.Builder.Resolver.ConstructArray(animal, null)),
            "byte bag" => bag(f.Built.Type("Byte")),
            "byte pair" => interner.GetOrCreateTupleType([f.Built.Type("Byte"), int32]),
            "long pair" => interner.GetOrCreateTupleType([f.Built.Type("Int64"), int32]),
            "read list" => readList,
            "sequence" => sequence,
            "object" => topmost,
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

        IMistType pairs(IMistType first)
        {
            return f.Builder.Resolver.ConstructArray(interner.GetOrCreateTupleType([first, int32]), null);
        }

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

    private static Dictionary<string, IMistType> EmittedTypes(BindingFragments f, ClassType cat, ClassType topmost)
    {
        var interner = f.Built.Interner;
        var int32 = f.Built.Type("Int32");
        var absent = new StructType(WellKnownTypes.Void.Name, WellKnownTypes.Void.Namespace, new Scope(null), null, null);
        var optionalCat = interner.GetOrCreateUnionType([cat, absent]);
        var color = new EnumType("Color", "Probe", f.Types, null, null) { UnderlyingType = int32 };
        color.MembersList.Add(new EnumMember("Red", isDefault: false, value: null));
        f.Types.DeclareTopLevelType("Color", color);

        var box = generic(HandBuiltModel.Class("Box"));
        var crate = generic(HandBuiltModel.Class("Crate"));
        crate.BaseType = (MistType)closed(box, crate.TypeParametersList[0]);
        var task = generic(new ClassType(WellKnownTypes.TaskGeneric.Name, WellKnownTypes.TaskGeneric.Namespace, new Scope(null), null, null) { Assembly = MistAssembly.Ambient });
        var optionalBox = closed(box, optionalCat);
        var optionalUnknown = interner.GetOrCreateUnionType([UnknownType.Instance, absent]);
        box.PropertiesList.Add(new Property("Held", optionalUnknown, DeclarationFragments.Public) { DeclaringType = box, Getter = new PropertyAccessor { IsAuto = true } });

        var tag = HandBuiltModel.Class("Tag");
        tag.CastOperatorsList.Add(new CastOperator(f.Built.Type("Int64"), new Parameter("value", tag), isImplicit: true,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }));
        var tagged = parameter(new TypeConstraint(tag));
        var circular = parameter(new KeywordConstraint(TypeParameterConstraintKind.Class));
        circular.ConstraintsList.Add(new TypeConstraint(circular));

        var buffer = generic(HandBuiltModel.Class("Buffer"));
        buffer.TypeParametersList[0].IsDependent = true;
        var intPair = interner.GetOrCreateTupleType([int32, int32]);
        var writtenPair = written("ValueTuple", int32, int32);
        var nullableInt = written("Nullable", int32);

        var types = new Dictionary<string, IMistType>(StringComparer.Ordinal)
        {
            ["cat function"] = interner.GetOrCreateFunctionType([int32], cat),
            ["optional cat function"] = interner.GetOrCreateFunctionType([int32], optionalCat),
            ["cat taker"] = interner.GetOrCreateFunctionType([cat], int32),
            ["optional cat taker"] = interner.GetOrCreateFunctionType([optionalCat], int32),
            ["color function"] = interner.GetOrCreateFunctionType([int32], color),
            ["object function"] = interner.GetOrCreateFunctionType([int32], topmost),
            ["color"] = color,
            ["box"] = closed(box, cat),
            ["optional box"] = optionalBox,
            ["unknown box"] = closed(box, UnknownType.Instance),
            ["int box"] = closed(box, int32),
            ["optional int box"] = closed(box, interner.GetOrCreateUnionType([int32, f.Built.Type("Void")])),
            ["crate"] = closed(crate, cat),
            ["box array"] = f.Builder.Resolver.ConstructArray(closed(box, cat), null),
            ["optional box array"] = f.Builder.Resolver.ConstructArray(optionalBox, null),
            ["box pair"] = interner.GetOrCreateTupleType([closed(box, cat), int32]),
            ["optional box pair"] = interner.GetOrCreateTupleType([optionalBox, int32]),
            ["task"] = closed(task, cat),
            ["void task"] = closed(task, f.Built.Type("Void")),
            ["pointer"] = new StructType("IntPtr", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            ["value type"] = new ClassType("ValueType", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            ["box parameter"] = parameter(new TypeConstraint(closed(box, cat))),
            ["class parameter"] = parameter(new KeywordConstraint(TypeParameterConstraintKind.Class)),
            ["struct parameter"] = parameter(new KeywordConstraint(TypeParameterConstraintKind.Struct)),
            ["tag parameter"] = tagged,
            ["chained tag parameter"] = parameter(new TypeConstraint(tagged)),
            ["circular parameter"] = circular,
            ["int pair"] = intPair,
            ["written pair"] = writtenPair,
            ["int pair box"] = closed(box, intPair),
            ["written pair box"] = closed(box, writtenPair),
            ["int pair function"] = interner.GetOrCreateFunctionType([int32], intPair),
            ["written pair function"] = interner.GetOrCreateFunctionType([int32], writtenPair),
            ["octet"] = interner.GetOrCreateTupleType([.. Enumerable.Repeat(int32, 8)]),
            ["written octet"] = written("ValueTuple", [.. Enumerable.Repeat(int32, 7), written("ValueTuple", int32)]),
            ["nullable int"] = nullableInt,
            ["nullable long"] = written("Nullable", f.Built.Type("Int64")),
            ["written byte pair"] = written("ValueTuple", f.Built.Type("Byte"), int32),
            ["nullable byte"] = written("Nullable", f.Built.Type("Byte")),
            ["nullable byte pair"] = written("Nullable", interner.GetOrCreateTupleType([f.Built.Type("Byte"), int32])),
            ["nullable int box"] = closed(box, nullableInt),
            ["optional unknown box"] = interner.GetOrCreateUnionType([closed(box, UnknownType.Instance), absent]),
            ["optional unknown"] = optionalUnknown,
            ["echo"] = interner.GetOrCreateFunctionType([optionalUnknown], optionalUnknown),
            ["buffer of three"] = closed(buffer, new LiftedType(int32, 3L)),
            ["buffer of four"] = closed(buffer, new LiftedType(int32, 4L)),
        };
        types["optional struct parameter"] = interner.GetOrCreateUnionType([types["struct parameter"], f.Built.Type("Void")]);

        foreach(var (name, type) in types)
        {
            _ = f.Local(name, type);
        }

        return types;

        IMistType written(string name, params IMistType[] arguments)
        {
            var definition = new StructType($"{name}<{new string(',', arguments.Length - 1)}>", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
            definition.TypeParametersList.AddRange(arguments.Select((_, i) => new TypeParameter($"T{i}", i, definition.Scope, definition)));
            return interner.GetOrCreateConstructedType(definition, arguments);
        }

        IMistType closed(ClassType definition, IMistType argument)
        {
            return interner.GetOrCreateConstructedType(definition, [argument]);
        }

        static ClassType generic(ClassType definition)
        {
            definition.TypeParametersList.Add(new TypeParameter("TItem", 0, definition.Scope, definition));
            return definition;
        }

        TypeParameter parameter(TypeParameterConstraint constraint)
        {
            var declared = new TypeParameter("TOther", 1, f.Types, null);
            declared.ConstraintsList.Add(constraint);
            return declared;
        }
    }

    private static readonly string[] Written =
    [
        "lambda", "number lambda", "optional cat lambda", "array lambda", "array", "lambda array", "text literal", "pair array", "pair array lambda",
        "pair array tuple", "sum", "number", "long number", "negative", "default", "number tuple", "sum tuple", "default tuple", "tuple", "void",
        "enum cast", "own enum cast", "switch", "unknown member", "unknown optional member", "call given unknown box", "call given unknown member",
        "call given cat", "coalesced unknown member",
    ];

    private static ExpressionNode[] Targets(string forms)
    {
        return [.. forms.Split(',').Select(form => Written.Contains(form) ? Targeted(form, "cat") : Value(form))];
    }

    private static ExpressionNode Targeted(string form, string element)
    {
        var array = list(Value(element));

        return form switch
        {
            "lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value("x"), "Int32") },
            "number lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Number("5"), "Int32") },
            "optional cat lambda" => new LambdaFormExpressionNode { Lambda = OptionalCatLambda() },
            "array lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(array, "Int32") },
            "array" => array,
            "lambda array" => list(new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Value(element), "Int32") }),
            "text literal" => BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"a\"") }),
            "pair array" => list(pair(Number("5"), Number("1"))),
            "pair array lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(list(pair(Number("5"), Number("1"))), "Int32") },
            "pair array tuple" => pair(list(pair(Number("5"), Number("1"))), Number("3")),
            "sum" => Sum("1", "2"),
            "number" => Number("5"),
            "long number" => Number("5L"),
            "negative" => BindingFragments.Expression(new NegateUnaryNode { Operand = MistAstGenerator.ExtractUnary(Number("5")) }),
            "default" => BindingFragments.Expression(new DefaultExpressionPrimaryNode { Type = BindingFragments.TypeName("Int32") }),
            "number tuple" => pair(Number("5"), Number("1")),
            "sum tuple" => pair(Sum("1", "2"), Number("4")),
            "default tuple" => pair(Targeted("default", element), Number("4")),
            "tuple" => pair(array, Number("3")),
            "void" => BindingFragments.Expression(new TypeLiteralExpressionPrimaryNode
            {
                TypeRef = new TypeReferenceNode { First = new VoidSingleTypeRefSingleTypeRefNode() },
            }),
            "enum cast" => enumCast("Day", "Monday"),
            "own enum cast" => enumCast("Color", "Red"),
            "unknown member" => BindingFragments.Expression(
                BindingFragments.Identifier("unknown box"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Held") }),
            "unknown optional member" => BindingFragments.Expression(
                BindingFragments.Identifier("optional unknown box"), new OptionalMemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Held") }),
            "call given unknown box" => echo(Value("unknown box")),
            "call given unknown member" => echo(Targeted("unknown member", element)),
            "call given cat" => echo(Value("cat")),
            "coalesced unknown member" => coalesced(Targeted("unknown member", element), Number("5")),
            _ => Selection("1", "2"),
        };

        static ExpressionNode echo(ExpressionNode argument)
        {
            return BindingFragments.Expression(
                BindingFragments.Identifier("echo"), new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(argument) });
        }

        static ExpressionNode coalesced(ExpressionNode left, ExpressionNode right)
        {
            left.AsAssignment().Target.LogicalOrs = [right.AsAssignment().Target.Left];
            return left;
        }

        static ExpressionNode enumCast(string type, string member)
        {
            return BindingFragments.Expression(new CastExpressionUnaryNode
            {
                TargetType = BindingFragments.TypeName("Int32"),
                Operand = MistAstGenerator.ExtractUnary(BindingFragments.Expression(
                    BindingFragments.Identifier(type), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token(member) })),
            });
        }

        static ExpressionNode list(ExpressionNode first)
        {
            return BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode { Elements = new ArrayElementListNode { First = first } });
        }

        static ExpressionNode pair(ExpressionNode first, ExpressionNode second)
        {
            return BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
            {
                First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = first },
                Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = second },
            });
        }
    }

    private static ExpressionLambdaLambdaExpressionNode OptionalCatLambda()
    {
        var lambda = BindingFragments.Lambda(Number("5"), "Cat");
        var parameter = (TypedLambdaParamLambdaParamNode)((ParenthesizedLambdaParamsLambdaParameterListNode)lambda.Params).Params!.LambdaParam;
        parameter.Type = new TypeReferenceNode
        {
            First = BindingFragments.TypeName("Cat").First,
            SingleTypeRefs = [new VoidSingleTypeRefSingleTypeRefNode()],
        };
        return lambda;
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
            return ((RelationalComparisonRelationalNode)expression.AsAssignment().Target.Left.Left.Left.Left).Left.Left.Left.Left.Left;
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