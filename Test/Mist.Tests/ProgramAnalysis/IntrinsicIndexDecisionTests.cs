using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class IntrinsicIndexDecisionTests
{
    [Theory]
    [Trait("Tier", "4")]
    [InlineData("int[3] array = [10, 20, 30]; var e = array[1];", "ArrayBounds", "Standard.Int32")]
    [InlineData("Span<int> span = stackalloc int[3]; var e = span[1];", "SpanBounds", "Standard.Int32", true)]
    [InlineData("ReadOnlySpan<int> readOnlySpan = stackalloc int[3]; var e = readOnlySpan[1];", "SpanBounds", "Standard.Int32", true)]
    [InlineData("string word = \"abc\"; var e = word[1];", "Standard.Int32", "Standard.Char")]
    public void StandardDeclarationsSupplyTheBoundParameterAndNoIndexer(string statement, string parameter, string element, bool span = false)
    {
        var (model, body) = BindStandard(statement);
        var access = LastAccess(body);

        Assert.Null(access.Indexer);
        Assert.Equal(parameter, access.ParameterType?.FullyQualifiedName);
        Assert.Same(model.TypesByFQN[element], access.Type);
        if(parameter != "Standard.Int32")
        {
            IntrinsicIndexBounds.AssertClosedParameter(access, parameter, model.TypesByFQN["Standard.Int32"]);
        }

        if(span)
        {
            var local = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
            var erased = Assert.IsType<ConstructedType>(local.Local.Type);
            var stack = Assert.IsType<StackallocExpression>(local.Initializer);
            var known = Assert.IsType<ConstructedType>(stack.Type);
            var definition = Assert.IsType<StructType>(erased.Definition);

            Assert.True(definition.IsRef);
            Assert.Same(definition, known.Definition);
            Assert.Equal(3L, Assert.IsType<LiftedType>(known.TypeArguments[1]).Value);
            Assert.IsNotType<LiftedType>(erased.TypeArguments[1]);
            Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        }
    }

    [Fact]
    [Trait("Tier", "4")]
    public void StandardArraySuppliesItsIndexParameterWithErasedLength()
    {
        var (model, body) = BindStandard("int[] unsized = [10, 20, 30]; var e = unsized[1];");
        var access = LastAccess(body);
        var receiver = Assert.IsType<LocalReferenceExpression>(access.Receiver);
        var array = Assert.IsType<ConstructedType>(receiver.Type);
        var integer = model.TypesByFQN["Standard.Int32"];

        Assert.Same(integer, Assert.IsType<UnknownValueType>(array.TypeArguments[1]).Domain);
        Assert.Same(integer, access.Type);
        IntrinsicIndexBounds.AssertClosedParameter(access, "ArrayBounds", integer);
        Assert.Null(access.Indexer);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void BindingAFromEndIndexLeavesNoAssignmentSlotAndRetainsRangeProof()
    {
        var (model, body) = BindStandard("int[3] array = [10, 20, 30]; var e = array[^1];");
        var access = LastAccess(body);
        var h = new HandBuiltModel();

        Assert.Null(access.ParameterType);
        Assert.Null(access.Indexer);
        var offset = Assert.IsType<UnaryExpression>(access.Index);
        var operand = Assert.IsType<LiteralExpression>(offset.Operand);
        var integer = model.TypesByFQN["Standard.Int32"];
        Assert.Equal(UnaryOperatorKind.FromEnd, offset.OperatorKind);
        Assert.Equal(1, operand.Value);
        Assert.Same(integer, operand.Type);
        Assert.Same(integer, access.Type);
        Assert.Empty(h.Analyze(new AssignabilityAnalyzer(), body));
        Assert.Empty(h.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("array", 0, 2)]
    [InlineData("string", 0, 2)]
    [InlineData("string", null, 1)]
    public void ComputedPositionsWithoutAnAssignmentSlotAreProvenByRangeAnalysis(string receiver, int? start, int end)
    {
        var h = new HandBuiltRefinements();
        var type = receiver == "array" ? h.Sequence(length: 3) : h.String;
        var value = Local(type, receiver == "array" ? "array" : "word");
        Expression position = start is { } low ? h.Slice(h.Literal(low), h.Literal(end)) : h.Back(h.Literal(end));
        var result = receiver == "array" ? ErasedArray(h) : start is not null ? h.String : h.Built.Type("Char");
        var access = new IndexExpression(HandBuiltModel.Node(), value, position, result);
        var declaration = receiver == "array" ? (Expression)ArrayInitializer(h) : h.Literal("abc");
        var body = HandBuiltModel.Block(Give(value, declaration), Give(Local(result, "e"), access));

        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), body));
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32", false)]
    [InlineData("SByte", false)]
    [InlineData("Byte", false)]
    [InlineData("Int16", false)]
    [InlineData("UInt16", false)]
    [InlineData("Char", false)]
    [InlineData("Color", false)]
    [InlineData("Counter", false)]
    [InlineData("Int32", true)]
    [InlineData("Char", true)]
    public void AnIndexThatReachesInt_IsJudgedOnlyForItsBoundsAtEveryIntrinsicIndexer(string source, bool literal)
    {
        var h = new HandBuiltRefinements();
        var nonnegative = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0, "ZeroOrPositiveInt");
        var syntax = ParsedSyntax.Parse(IntrinsicIndexBounds.DomainDeclaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var domain = new TypeAlias("ZeroOrPositiveInt", "Standard", null, null, syntax)
        {
            AliasedType = nonnegative,
            Modifiers = DeclarationFragments.Public,
        };
        var span = spanFamily("Span");
        var readOnly = spanFamily("ReadOnlySpan");
        var array = Assert.IsType<ConstructedType>(h.Sequence(length: 3));
        Assert.IsAssignableFrom<ConcreteType>(array.Definition).TypeParametersList[1].Domain = domain;
        var unsized = ErasedArray(h);
        var receivers = new (LocalReferenceExpression Storage, Expression Value, string Destination)[]
        {
            (Local(array, "array"), ArrayInitializer(h), "a"),
            (Local(unsized, "unsized"), ArrayInitializer(h), "u"),
            (Local(span.Erased, "span"), new StackallocExpression(HandBuiltModel.Node(), h.Int, h.Literal(3), span.Known), "s"),
            (Local(readOnly.Erased, "readOnlySpan"), new StackallocExpression(HandBuiltModel.Node(), h.Int, h.Literal(3), readOnly.Known), "r"),
            (Local(h.String, "word"), h.Literal("abc"), "w"),
        };
        var statements = receivers.Select(pair => (Statement)Give(pair.Storage, pair.Value)).ToList();
        var writes = new List<Statement>();
        var writtenType = source switch
        {
            "Color" => (IMistType)HandBuiltModel.Enum("Color", h.Built.Type("Byte")),
            "Counter" => HandBuiltModel.Class("Counter"),
            _ => h.Built.Type(source),
        };
        var local = Local(writtenType, "i");
        CastOperator? conversion = null;
        Constructor? constructor = null;
        if(source == "Counter" && writtenType is ClassType counter)
        {
            conversion = HandBuiltModel.Conversion(counter, counter, h.Int);
            constructor = new Constructor("Counter", counter, [], DeclarationFragments.Public) { DeclaringType = counter };
            counter.ConstructorsList.Add(constructor);
        }

        if(!literal)
        {
            var node = HandBuiltModel.Node();
            var initializer = source switch
            {
                "Char" => h.Literal('a', writtenType),
                "Color" => new MemberAccessExpression(node, new TypeReferenceExpression(node, writtenType), "Green", writtenType,
                    member: new EnumMemberResult(new EnumMember("Green", false, h.Literal((byte)1, h.Built.Type("Byte"))), writtenType)),
                "Counter" => (Expression)new NewExpression(node, writtenType, [], constructor, [], []),
                _ => h.Literal(1),
            };
            statements.Add(Give(local, initializer));
        }

        foreach(var ((receiver, _, destination), index) in receivers.Select((pair, i) => (pair, i)))
        {
            var isString = index == 4;
            var isWrite = !literal && index is 0 or 2;
            Expression value = literal ? h.Literal(source == "Char" ? (object)'a' : 1, writtenType) : Read(local.Local);
            var parameter = isString ? h.Int : bounds((ConstructedType)receiver.Type, index < 2 ? "ArrayBounds" : "SpanBounds");
            if(isString && conversion is not null)
            {
                value = new ImplicitConversionExpression(HandBuiltModel.Node(), value, parameter,
                    [new ConversionFunction(conversion, writtenType, h.Int)]);
            }

            var element = isString ? h.Built.Type("Char") : h.Int;
            IndexExpression readAt()
            {
                return new(HandBuiltModel.Node(), Read(receiver.Local), value, element) { ParameterType = parameter };
            }

            var read = Local(element, destination);
            statements.Add(Give(read, readAt()));
            if(isWrite)
            {
                writes.Add(Evaluate(Assign(readAt(), read)));
            }
        }

        var body = HandBuiltModel.Block([.. statements, .. writes]);
        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), body));
        Assert.All(h.Built.Analyze(new RefinementAnalyzer(), body),
            diagnostic => Assert.Contains(diagnostic.Number.Value, new[] { "MIST0274", "MIST0275" }));

        RefinedType bounds(ConstructedType sequence, string name)
        {
            var length = Assert.IsAssignableFrom<ConcreteType>(sequence.Definition).TypeParametersList[1];
            var upper = h.Compare(nonnegative, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), length));
            var declaration = RefinePattern(nonnegative, new ConjunctionPattern(HandBuiltModel.Node(), nonnegative, [upper]), name);
            var argument = sequence.TypeArguments[1] is UnknownType
                ? h.Built.Interner.GetOrCreateUnknownValue(domain)
                : sequence.TypeArguments[1];
            return declaration.Close(nonnegative, new Dictionary<TypeParameter, IMistType> { [length] = argument });
        }

        (IMistType Known, IMistType Erased) spanFamily(string name)
        {
            var definition = new StructType(name + "<,>", "Standard", null, null, null)
            {
                Modifiers = new MemberModifiers { IsIntrinsic = true, IsRef = true },
            };
            var element = new TypeParameter("Element", 0, definition.Scope, definition);
            var length = new TypeParameter("Length", 1, definition.Scope, definition) { IsDependent = true, Domain = domain };
            definition.TypeParametersList.AddRange([element, length]);
            var known = h.Built.Interner.GetOrCreateConstructedType(definition, [h.Int, new LiftedType(h.Int, 3L)]);
            var erased = h.Built.Interner.GetOrCreateConstructedType(definition, [h.Int, UnknownType.Instance]);
            return (known, erased);
        }
    }

    private static ConstructedType ErasedArray(HandBuiltRefinements h)
    {
        var sized = Assert.IsType<ConstructedType>(h.Sequence(length: 3));
        return h.Built.Interner.GetOrCreateConstructedType(sized.Definition,
            [h.Int, h.Built.Interner.GetOrCreateUnknownValue(h.Int)]);
    }

    private static ArrayLiteralExpression ArrayInitializer(HandBuiltRefinements h)
    {
        return new ArrayLiteralExpression(HandBuiltModel.Node(), h.Int, [h.Literal(10), h.Literal(20), h.Literal(30)], h.Sequence(length: 3))
        {
            IsTargetTyped = true,
        };
    }

    private static (ProgramModel.Model.ProgramModel Model, Block Body) BindStandard(string statement)
    {
        var model = StandardModelProbe.Build(statement, out var diagnostics);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");
        return (model, run.Body!);
    }

    private static IndexExpression LastAccess(Block body)
    {
        return Assert.IsType<IndexExpression>(body.Statements.OfType<LocalDeclarationStatement>().Last().Initializer);
    }
}