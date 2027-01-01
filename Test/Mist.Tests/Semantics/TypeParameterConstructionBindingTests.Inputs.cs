using Mist.Generated;
using Mist.ProgramModel;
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

    private static string[] Targets(string forms)
    {
        return [.. forms.Split(',').Select(form => Written.Contains(form) ? Targeted(form, "cat") : form.Replace(' ', '_'))];
    }

    private static string Targeted(string form, string element)
    {
        return form switch
        {
            "lambda" => "(Int32 x) => x",
            "number lambda" => "(Int32 x) => 5",
            "optional cat lambda" => "(Cat | void x) => 5",
            "array lambda" => $"(Int32 x) => [{element}]",
            "array" => $"[{element}]",
            "lambda array" => $"[(Int32 x) => {element}]",
            "text literal" => "\"a\"",
            "pair array" => "[(5, 1)]",
            "pair array lambda" => "(Int32 x) => [(5, 1)]",
            "pair array tuple" => "([(5, 1)], 3)",
            "sum" => "1 + 2",
            "number" => "5",
            "long number" => "5L",
            "negative" => "-5",
            "default" => "default(Int32)",
            "number tuple" => "(5, 1)",
            "sum tuple" => "(1 + 2, 4)",
            "default tuple" => "(default(Int32), 4)",
            "tuple" => $"([{element}], 3)",
            "void" => "void",
            "enum cast" => "(Int32)Day.Monday",
            "own enum cast" => "(Int32)Color.Red",
            "unknown member" => "unknown_box.Held",
            "unknown optional member" => "optional_unknown_box?.Held",
            "call given unknown box" => "echo(unknown_box)",
            "call given unknown member" => "echo(unknown_box.Held)",
            "call given cat" => "echo(cat)",
            "coalesced unknown member" => "unknown_box.Held ?? 5",
            _ => "text switch { _ => 1, _ => 2 }",
        };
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

        return ConstructWritten(f, [.. types.Select((_, i) => $"value{i}")]);
    }

    private static Expression ConstructWritten(BindingFragments f, params string[] arguments)
    {
        var creation = ParsedSyntax.Postfix($"new T({string.Join(", ", arguments)})");
        var fixtureNames = f.Scope.Locals.Keys.Where(name => name.Contains(' ', StringComparison.Ordinal))
            .ToDictionary(name => name.Replace(' ', '_'), StringComparer.Ordinal);
        if(fixtureNames.Count != 0)
        {
            RestoreFixtureNames(creation, fixtureNames);
        }

        return PostfixBinder.BindPostfix(creation, f.Binding, f.Builder);
    }

    private static void RestoreFixtureNames(Storm.Runtime.SyntaxNode node, IReadOnlyDictionary<string, string> fixtureNames)
    {
        // These fixture locals contain spaces, so their original identifier tokens have no Mist spelling.
        if(node is IdentifierExpressionPrimaryNode identifier && fixtureNames.TryGetValue(identifier.Name.Lexeme, out var original))
        {
            identifier.Name = BindingFragments.Token(original);
        }

        foreach(var child in node.Children())
        {
            if(child is not null)
            {
                RestoreFixtureNames(child, fixtureNames);
            }
        }
    }
}