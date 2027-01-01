using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AllocationBindingTests
{
    private readonly BindingFragments f = new();
    private readonly StructType local = HandBuiltModel.Struct("Pair<>");
    private readonly StructType pair = new("Pair<>", "Ns", null, null, null);
    private readonly StructType point = new("Point", "Ns", null, null, null);

    private ClassType Integer => f.Built.Type("Int32");

    public AllocationBindingTests()
    {
        foreach(var name in new[] { "Array<,>", "Span<,>", "ReadOnlySpan<,>" })
        {
            MemberType sequence = name == "Array<,>" ? f.Built.Type(name)
                : new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
            sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
            sequence.TypeParametersList.Add(new TypeParameter("Length", 1, sequence.Scope, sequence) { IsDependent = true, Domain = HandBuiltModel.Refined(Integer, "ZeroOrPositiveInt") });
            f.Register(sequence);
        }

        local.TypeParametersList.Add(new TypeParameter("T", 0, local.Scope, local));
        pair.TypeParametersList.Add(new TypeParameter("T", 0, pair.Scope, pair));
        f.Register(local);
        _ = f.Built.Model.RegisterType(pair);
        _ = f.Built.Model.RegisterType(point);
    }

    [Theory]
    [InlineData("new", "Pair", true)]
    [InlineData("new", "Ns.Point", false)]
    [InlineData("new", "Ns.Pair", true)]
    [InlineData("new", "PointAlias", false)]
    [InlineData("new", "PairAlias", true)]
    [InlineData("new", "IntPairAlias", false)]
    [InlineData("new", "PairAliasChain", true)]
    [InlineData("new", "Ns.IntPair", false)]
    [InlineData("stackalloc", "Pair", true)]
    [InlineData("stackalloc", "Ns.Point", false)]
    [InlineData("stackalloc", "Ns.Pair", true)]
    [InlineData("stackalloc", "PointAlias", false)]
    [InlineData("stackalloc", "PairAlias", true)]
    [InlineData("stackalloc", "IntPairAlias", false)]
    [InlineData("stackalloc", "PairAliasChain", true)]
    [InlineData("stackalloc", "Ns.IntPair", false)]
    public void NamedElementsShareOrdinaryIdentity(string kind, string name, bool generic)
    {
        var open = Alias("PairAlias<>", t => f.Built.Interner.GetOrCreateConstructedType(pair, [t]));
        _ = Alias("PairAliasChain<>", t => f.Builder.Resolver.ExpandAlias(open, [t]));
        var closed = f.Built.Interner.GetOrCreateConstructedType(pair, [Integer]);
        f.Register(new TypeAlias("PointAlias", "Probe", f.Types, null, ParsedSyntax.Parse("type PointAlias = Ns.Point;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = point });
        f.Register(new TypeAlias("IntPairAlias", "Probe", f.Types, null, ParsedSyntax.Parse("type IntPairAlias = Ns.Pair<int>;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = closed });
        _ = f.Built.Model.RegisterType(new TypeAlias("IntPair", "Ns", f.Types, null, ParsedSyntax.Parse("type IntPair = Ns.Pair<int>;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = closed });

        var element = CheckIdentity(kind, generic ? $"{name}<int>" : name);

        if(name is "PointAlias" or "Ns.Point")
        {
            Assert.Same(point, element);
        }
        else
        {
            var constructed = Assert.IsType<ConstructedType>(element);
            Assert.Same(name == "Pair" ? local : pair, constructed.Definition);
            Assert.Same(Integer, Assert.Single(constructed.TypeArguments));
        }
    }

    [Theory]
    [InlineData("new", "Pair", 0, "Pair")]
    [InlineData("new", "Pair", 2, "Pair<,>")]
    [InlineData("new", "Ns.Pair", 2, "Ns.Pair<,>")]
    [InlineData("new", "Ns.Point", 1, "Ns.Point<>")]
    [InlineData("new", "PairAlias", 2, "PairAlias<,>")]
    [InlineData("new", "Ns.Missing", 1, "Ns.Missing<>")]
    [InlineData("new", "Missing", 0, "Missing")]
    [InlineData("stackalloc", "Pair", 0, "Pair")]
    [InlineData("stackalloc", "Pair", 2, "Pair<,>")]
    [InlineData("stackalloc", "Ns.Pair", 2, "Ns.Pair<,>")]
    [InlineData("stackalloc", "Ns.Point", 1, "Ns.Point<>")]
    [InlineData("stackalloc", "PairAlias", 2, "PairAlias<,>")]
    [InlineData("stackalloc", "Ns.Missing", 1, "Ns.Missing<>")]
    [InlineData("stackalloc", "Missing", 0, "Missing")]
    public void InvalidElementsReportNameAndArity(string kind, string name, int arity, string requested)
    {
        _ = Alias("PairAlias<>", t => new ConstructedType(pair, [t]));
        var type = arity == 0 ? name : $"{name}<{string.Join(", ", Enumerable.Repeat("int", arity))}>";
        var (allocation, syntax) = Bind(kind, type);
        var element = Element(allocation);

        Missing(requested, syntax);
        _ = Assert.IsType<ErrorType>(element);
    }

    [Theory]
    [InlineData("new", "Ns.Pair")]
    [InlineData("stackalloc", "Ns.Pair")]
    [InlineData("new", "func")]
    [InlineData("stackalloc", "func")]
    public void MissingArgumentsAreReportedAtTheInnerName(string kind, string name)
    {
        var type = name == "func" ? "func<Missing, int>" : "Ns.Pair<Missing>";
        var (allocation, syntax) = Bind(kind, type);
        var element = Element(allocation);
        var first = syntax switch
        {
            FuncElementTypeRefElementTypeRefNode function => function.TypeArgs.TypeArgument,
            NamedElementTypeRefElementTypeRefNode named => named.TypeArgs!.TypeArgument,
            _ => throw new InvalidOperationException(type),
        };
        var missing = ((TypeReferenceTypeArgumentTypeArgumentNode)first).Type.First;

        Missing("Missing", missing);
        if(name == "Ns.Pair")
        {
            var constructed = Assert.IsType<ConstructedType>(element);
            Assert.Same(pair, constructed.Definition);
            _ = Assert.IsType<ErrorType>(Assert.Single(constructed.TypeArguments));
        }
    }

    [Theory]
    [InlineData("new", "func")]
    [InlineData("new", "Func")]
    [InlineData("new", "Mapper")]
    [InlineData("new", "Callback")]
    [InlineData("stackalloc", "func")]
    [InlineData("stackalloc", "Func")]
    [InlineData("stackalloc", "Mapper")]
    [InlineData("stackalloc", "Callback")]
    public void FunctionElementsShareOrdinaryIdentity(string kind, string name)
    {
        var func = f.Built.Type("Func<,>");
        func.TypeParametersList.Add(new TypeParameter("TArgs", 0, func.Scope, func) { PackKind = TypePackKind.Unbracketed, Domain = HandBuiltModel.Class("TypeArray") });
        func.TypeParametersList.Add(new TypeParameter("TResult", 1, func.Scope, func));
        f.Register(func);
        _ = Alias("Mapper<>", t => f.Built.Interner.GetOrCreateFunctionType([t], Integer));
        f.Register(new TypeAlias("Callback", "Probe", f.Types, null, ParsedSyntax.Parse("type Callback = func;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = f.Built.Interner.GetOrCreateFunctionType([], f.Built.Type("Void")) });

        var type = name switch
        {
            "Callback" => name,
            "Mapper" => "Mapper<int>",
            _ => $"{name}<int, int>",
        };
        var element = CheckIdentity(kind, type);

        var function = Assert.IsType<FunctionType>(element);
        Assert.Same(name == "Callback" ? f.Built.Type("Void") : Integer, function.ReturnType);
        Assert.Equal<IMistType>(name == "Callback" ? [] : [Integer], function.ParameterTypes);
    }

    [Theory]
    [InlineData("new", false)]
    [InlineData("stackalloc", false)]
    [InlineData("new", true)]
    [InlineData("stackalloc", true)]
    public void GenericElementsRecordArgumentsAtTheElement(string kind, bool byRef)
    {
        var carrier = new StructType("ConstructorCarrier<>", "Ns", null, null, null);
        var parameter = new TypeParameter("T", 0, carrier.Scope, carrier);
        parameter.ConstraintsList.Add(new ConstructorConstraint([Integer]));
        carrier.TypeParametersList.Add(parameter);
        _ = f.Built.Model.RegisterType(carrier);
        var reference = RefPoint();
        var argument = byRef ? reference : point;
        var name = byRef ? "Ns.Pair" : "Ns.ConstructorCarrier";
        var (allocation, syntax) = Bind(kind, $"{name}<{argument.FullyQualifiedName}>");
        var element = Assert.IsType<ConstructedType>(Element(allocation));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(byRef ? pair : carrier, element.Definition);
        Assert.Same(argument, Assert.Single(element.TypeArguments));
        var registry = f.Built.Model.ConstructorConstraintClosures;
        var closing = Assert.Single(registry.Closings);
        Assert.Same(element.Definition, closing.Parameter.DeclaringType);
        Assert.Same(argument, closing.Argument);
        Assert.Same(syntax, closing.Node);
        if(!byRef)
        {
            var witness = Assert.Single(registry.Closures);
            Assert.Same(argument, witness.TypeArgument);
            Assert.Same(Integer, Assert.Single(witness.Signature));
            Assert.Same(syntax, witness.Node);
        }
    }

    [Theory]
    [InlineData("new", "Ns.Owner")]
    [InlineData("new", "OwnerAlias")]
    [InlineData("new", "Ns.NonStampable")]
    [InlineData("new", "Ns.RefPoint")]
    [InlineData("stackalloc", "Ns.Owner")]
    [InlineData("stackalloc", "OwnerAlias")]
    [InlineData("stackalloc", "Ns.NonStampable")]
    [InlineData("stackalloc", "Ns.RefPoint")]
    public void StorageChecksReceiveTheResolvedElement(string kind, string name)
    {
        var owner = new ClassType("Owner", "Ns", null, null, null);
        _ = f.Built.Model.RegisterType(owner);
        f.Register(new TypeAlias("OwnerAlias", "Probe", f.Types, null, ParsedSyntax.Parse("type OwnerAlias = Ns.Owner;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = owner });
        var box = new StructType("NonStampable<>", "Ns", null, null, null);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        _ = f.Built.Model.RegisterType(box);
        var reference = RefPoint();
        var generic = name == "Ns.NonStampable";

        var element = Element(Bind(kind, generic ? $"{name}<String>" : name).Allocation);

        Assert.Empty(f.Diagnostics.Admitted);
        IMistType expected = generic ? f.Built.Interner.GetOrCreateConstructedType(box, [f.Built.Type("String")])
            : name == "Ns.RefPoint" ? reference : owner;
        Assert.Same(expected, element);
    }

    [Theory]
    [InlineData("var", "0", 0)]
    [InlineData("var", "2", 2)]
    [InlineData("var", "0x2", 2)]
    [InlineData("var", "2147483647", int.MaxValue)]
    [InlineData("Span", "2", 2)]
    [InlineData("ReadOnlySpan", "0", 0)]
    [InlineData("ReadOnlySpan", "2", 2)]
    [InlineData("Span", "4", 4, false, true)]
    [InlineData("ReadOnlySpan", "3", 3, false, true)]
    [InlineData("var", "4", 4)]
    [InlineData("Span", "2", 2, true, true)]
    public void LiteralSizesSelectTheInternedSpan(string target, string size, int length, bool userStruct = false, bool alias = false)
    {
        var family = target == "var" ? "Standard.Span" : $"Standard.{target}";
        var definition = f.Built.Model.TypesByFQN[$"{family}<,>"];
        f.Register(point);
        IMistType element = userStruct ? point : Integer;
        var elementName = userStruct ? "Point" : "int";
        var written = ParsedSyntax.Parse(
            $"{family}<{elementName}, {length.ToString(CultureInfo.InvariantCulture)}>", MistParser.WithPositions.ParseSingleTypeRef);
        var expected = f.Builder.Resolver.Resolve(written, f.Scope);
        if(alias)
        {
            _ = Alias(target + "<>", t => new ConstructedType(definition, [t, UnknownType.Instance]));
        }

        var declared = target == "var" ? "var"
            : alias ? $"{target}<{elementName}>" : $"{family}<{elementName}, unknown>";
        var local = BindStackalloc(declared, elementName, size);
        var allocation = Assert.IsType<StackallocExpression>(local.Initializer);
        var localType = Assert.IsType<ConstructedType>(local.Local.Type);
        Assert.Same(definition, localType.Definition);
        Assert.Same(element, localType.TypeArguments[0]);
        if(target == "var")
        {
            Assert.Same(allocation.Type, localType);
        }
        else
        {
            Assert.Same(UnknownType.Instance, localType.TypeArguments[1]);
        }

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(element, allocation.ElementType);
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        Assert.Same(expected, result);
        Assert.Same(definition, result.Definition);
        Assert.Same(element, result.TypeArguments[0]);
        var lifted = Assert.IsType<LiftedType>(result.TypeArguments[1]);
        Assert.Same(Integer, lifted.Type);
        Assert.Equal((long)length, lifted.Value);
        Assert.Equal(length, Assert.IsType<LiteralExpression>(allocation.Size).Value);
    }

    [Theory]
    [InlineData("Span", "int")]
    [InlineData("ReadOnlySpan", "int")]
    [InlineData("Span", "Pair")]
    [InlineData("ReadOnlySpan", "Pair")]
    [InlineData("Span", "PairAlias")]
    [InlineData("ReadOnlySpan", "ClosedPairAlias")]
    [InlineData("Span", "Pair", true)]
    [InlineData("ReadOnlySpan", "Pair", true)]
    public void KnownLengthsWidenToUnknown(string family, string name, bool explicitLength = false)
    {
        var definition = f.Built.Model.TypesByFQN["Standard." + family + "<,>"];
        var closed = f.Built.Interner.GetOrCreateConstructedType(local, [Integer]);
        _ = Alias("PairAlias<>", t => new ConstructedType(local, [t]));
        f.Register(new TypeAlias("ClosedPairAlias", "Probe", f.Types, null, ParsedSyntax.Parse("type ClosedPairAlias = Pair<int>;", MistParser.WithPositions.ParseTypeAliasDeclaration)) { AliasedType = closed });
        _ = Alias(family + "<>", t => new ConstructedType(definition, [t, UnknownType.Instance]));
        IMistType element = name == "int" ? Integer : closed;
        var elementName = name is "Pair" or "PairAlias" ? $"{name}<int>" : name;
        var typeArgument = name == "int" ? "int" : "Pair<int>";
        var declared = explicitLength ? $"{family}<{typeArgument}, unknown>" : $"{family}<{typeArgument}>";
        var declaration = BindStackalloc(declared, elementName, "2");
        var target = Assert.IsType<ConstructedType>(declaration.Local.Type);
        Assert.Same(definition, target.Definition);
        Assert.Same(element, target.TypeArguments[0]);
        var allocation = Assert.IsType<StackallocExpression>(declaration.Initializer);

        Assert.Empty(f.Diagnostics.Admitted);
        _ = Assert.IsType<UnknownType>(target.TypeArguments[1]);
        Assert.Same(element, allocation.ElementType);
        var actual = Assert.IsType<ConstructedType>(allocation.Type);
        Assert.Same(definition, actual.Definition);
        Assert.Equal(2L, Assert.IsType<LiftedType>(actual.TypeArguments[1]).Value);
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(allocation.Type, target, f.Built.Interner));
    }

    [Fact]
    public void BooleanLengthCannotWidenToAnUnknownIntegerLength()
    {
        var boolean = ParsedSyntax.Parse("Standard.Span<int, true>", MistParser.WithPositions.ParseTypeReference);
        var source = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(boolean, f.Scope));
        var unknown = ParsedSyntax.Parse("Standard.Span<int, unknown>", MistParser.WithPositions.ParseTypeReference);
        var target = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(unknown, f.Scope));

        Assert.Empty(f.Diagnostics.Admitted);
        var literal = Assert.IsType<LiftedType>(source.TypeArguments[1]);
        Assert.Same(f.Built.Type("Boolean"), literal.Type);
        Assert.True(Assert.IsType<bool>(literal.Value));
        Assert.Same(UnknownType.Instance, target.TypeArguments[1]);
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(source, target, f.Built.Interner));
    }

    private LocalDeclarationStatement BindStackalloc(string declared, string element, string size)
    {
        var statement = ParsedSyntax.Statement($"{declared} actual = stackalloc {element}[{size}];");
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(statement, f.Binding, f.Builder));
    }

    private IMistType CheckIdentity(string kind, string type)
    {
        var ordinary = ParsedSyntax.Parse(type, MistParser.WithPositions.ParseSingleTypeRef);
        var expected = f.Builder.Resolver.Resolve(ordinary, f.Scope);
        var (allocation, _) = Bind(kind, type);
        Assert.Empty(f.Diagnostics.Admitted);
        var element = Element(allocation);
        Assert.Same(expected, element);
        Assert.Same(element, Assert.IsType<ConstructedType>(allocation.Type).TypeArguments[0]);
        return element;
    }

    private void Missing(string name, Storm.Runtime.SyntaxNode node)
    {
        var error = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("MIST0298", error.Number.Value);
        Assert.Contains(name, error.Message, StringComparison.Ordinal);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, error.Location);
        Assert.NotEqual(error.Position().Start, error.Position().End);
    }

    private TypeAlias Alias(string name, Func<TypeParameter, IMistType> target)
    {
        var declaration = ParsedSyntax.Parse($"type {name.TrimEnd('<', '>')}<T> = T;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias(name, "Probe", f.Types, null, declaration);
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = target(parameter);
        f.Register(alias);
        return alias;
    }

    private StructType RefPoint()
    {
        var reference = new StructType("RefPoint", "Ns", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        _ = f.Built.Model.RegisterType(reference);
        return reference;
    }

    private (Expression Allocation, ElementTypeRefNode Element) Bind(string kind, string element)
    {
        var node = ParsedSyntax.Parse($"{kind} {element}[2]", MistParser.WithPositions.ParsePrimary);
        var syntax = node switch
        {
            ArrayCreationExpressionPrimaryNode array => array.Type,
            StackallocExpressionPrimaryNode stack => stack.Type,
            _ => throw new InvalidOperationException(kind),
        };
        return (ExpressionBinder.BindPrimary(node, f.Binding, f.Builder), syntax);
    }

    private static IMistType Element(Expression allocation)
    {
        return allocation is ArrayCreationExpression array ? array.ElementType : Assert.IsType<StackallocExpression>(allocation).ElementType;
    }
}