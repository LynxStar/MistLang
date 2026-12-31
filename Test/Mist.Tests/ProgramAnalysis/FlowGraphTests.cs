using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowGraphTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly Method writeLine;

    public FlowGraphTests()
    {
        var console = HandBuiltModel.Class("Console");
        writeLine = new Method("WriteLine", h.Built.Type("Void"), [new Parameter("value", h.Int)],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = console,
        };
        console.MethodsList.Add(writeLine);
    }

    [Theory]
    [InlineData("if and assignment")]
    [InlineData("short circuit with binding")]
    [InlineData("guarded switch")]
    [InlineData("void coalescing")]
    [InlineData("while and foreach")]
    [InlineData("for")]
    [InlineData("lambda")]
    [InlineData("local function")]
    public void EveryExpressionIsEvaluatedAtMostOncePerBlock(string form)
    {
        var body = Body(form);
        var graph = FlowGraphBuilder.Build(body);

        var evaluated = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var inlined = graph.Nested.Keys.SelectMany(creator => BodyWalker.DescendantsAndSelf(creator).Skip(1))
            .ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var block in graph.Blocks)
        {
            var onThisBlock = block.Steps.Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node).ToList();
            Assert.Equal(onThisBlock.Count, onThisBlock.Distinct(ReferenceEqualityComparer.Instance).Count());
            evaluated.UnionWith(onThisBlock);
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            if(node is Expression expression && !inlined.Contains(node) && !IsAssignmentTarget(body, expression))
            {
                Assert.Contains(expression, evaluated);
            }
        }
    }

    [Fact]
    public void AFieldInitializerIsEvaluatedAsAnExpressionRoot()
    {
        var initializer = h.Literal(1);
        var graph = FlowGraphBuilder.Build(initializer);
        Assert.Collection(graph.Entry.Steps,
            step =>
            {
                Assert.Equal(FlowStepKind.Evaluate, step.Kind);
                Assert.Same(initializer, step.Node);
            },
            step =>
            {
                Assert.Equal(FlowStepKind.End, step.Kind);
                Assert.Same(initializer, step.Node);
            });
        Assert.Same(graph.Exit, Assert.Single(graph.Entry.Successors));
    }

    [Fact]
    public void ALiteralTrueConditionHasNoFalseExit()
    {
        var x = Local(h.Int, "x");
        var loop = new WhileStatement(h.Literal(true), HandBuiltModel.Block(
            Evaluate(Assign(x, h.Literal(1))), new BreakStatement()));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(x.Local, null), loop, Print(Read(x.Local)));
        var graph = FlowGraphBuilder.Build(body);
        var condition = body.Statements.OfType<WhileStatement>().Single().Condition;
        var header = graph.Blocks.Single(block => block.Steps.Any(step => ReferenceEquals(step.Node, condition)));

        _ = Assert.Single(header.Successors);
    }

    [Fact]
    public void ALocalFunctionBodyIsAGraphOfItsOwn()
    {
        var body = Body("local function");
        var graph = FlowGraphBuilder.Build(body);
        var function = body.Statements.OfType<LocalFunctionStatement>().Single();
        var inner = BodyWalker.DescendantsAndSelf(function.Body).ToHashSet(ReferenceEqualityComparer.Instance);

        Assert.DoesNotContain(graph.Blocks.SelectMany(block => block.Steps), step => inner.Contains(step.Node));
        Assert.Contains(graph.Blocks.SelectMany(block => block.Steps), step => step.Kind == FlowStepKind.Evaluate && ReferenceEquals(step.Node, function));
        var nested = graph.Nested[function];
        Assert.Contains(nested.Blocks.SelectMany(block => block.Steps), step => step.Kind == FlowStepKind.Introduce && step.Variable == function.Parameters[0]);
        Assert.Contains(nested.Blocks.SelectMany(block => block.Steps), step => inner.Contains(step.Node));
    }

    [Theory]
    [InlineData("void Show() { }")]
    [InlineData("int Half(int x) where x > 0 { return x / 2; }")]
    public void LocalFunctionSignatureSitesShareTheOuterGraphPosition(string source)
    {
        var syntax = Assert.IsType<LocalFunctionDeclarationStatementStatementNode>(ParsedSyntax.Statement(source)).LocalFunction;
        var parameter = syntax.Parameters is null ? null
            : new Parameter("x", h.Refine(h.Int, ComparisonKind.GreaterThan, 0, name: null));
        var local = parameter is null ? null : new LocalVariable("x", parameter.Type) { Parameter = parameter };
        var returnType = local is null ? h.Built.Type("Void") : h.Int;
        var body = local is null ? HandBuiltModel.Block() : HandBuiltModel.Block(
            new ReturnStatement(h.Binary(Read(local), BinaryOperatorKind.Divide, h.Literal(2), h.Int), h.Int));
        var method = new Method(syntax.Name.Lexeme, returnType, parameter is null ? [] : [parameter], default)
        {
            DeclarationNode = syntax,
            Body = body,
        };
        var function = new LocalFunctionStatement(method, local is null ? [] : [local]);
        var graph = FlowGraphBuilder.Build(HandBuiltModel.Block(function));

        var site = graph.LocalFunctionSites[function];
        Assert.Same(site, graph.SyntaxSites[syntax.ReturnType]);
        if(syntax.Parameters is not null)
        {
            Assert.Same(site, graph.SyntaxSites[syntax.Parameters]);
        }

        Assert.All(syntax.Constraints, clause => Assert.Same(site, graph.SyntaxSites[clause]));
    }

    [Fact]
    public void ALambdaBodyIsAGraphOfItsOwn()
    {
        var body = Body("lambda");
        var graph = FlowGraphBuilder.Build(body);
        var lambda = BodyWalker.DescendantsAndSelf(body).OfType<LambdaExpression>().Single();
        var inner = BodyWalker.DescendantsAndSelf(lambda.Body!).ToHashSet(ReferenceEqualityComparer.Instance);

        Assert.DoesNotContain(graph.Blocks.SelectMany(block => block.Steps), step => inner.Contains(step.Node));
        var nested = graph.Nested[lambda];
        Assert.Contains(nested.Blocks.SelectMany(block => block.Steps), step => step.Kind == FlowStepKind.Introduce && step.Variable == lambda.Parameters[0]);
        Assert.Contains(nested.Blocks.SelectMany(block => block.Steps), step => inner.Contains(step.Node));
    }

    [Fact]
    public void APatternBindingIsBoundOnTheMatchedPathOnly()
    {
        var union = Assert.IsType<UnionType>(h.Built.Interner.GetOrCreateUnionType([h.Int, h.String]));
        var value = Local(union, "mixed");
        var matched = PatternLocal(h.Int, "k");
        var body = HandBuiltModel.Block(new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), value,
            new TypeTestPattern(HandBuiltModel.Node(), h.Int, matched, h.Int) { UnionInput = union }, h.Bool),
            HandBuiltModel.Block(Print(Read(matched))), HandBuiltModel.Block(Print(h.Literal(42))), conditionBinds: true));
        var graph = FlowGraphBuilder.Build(body);
        var solution = FlowSolution<int>.Solve(graph, new BindCount(), 0);
        var atRead = new List<int>();
        var atElse = new List<int>();

        solution.Replay((state, step) =>
        {
            if(step.Node is LocalReferenceExpression { Local.Name: "k" })
            {
                atRead.Add(state);
            }
            else if(IsLiteral(step.Node, 42))
            {
                atElse.Add(state);
            }
        });

        Assert.Equal([1], atRead);
        Assert.Equal([0], atElse);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PropertyPatternBindingsAreBoundTogetherOnTheMatchedPathOnly(bool explicitlyTyped)
    {
        var dog = HandBuiltModel.Class("Dog");
        var valueType = explicitlyTyped ? UnknownType.Instance
            : h.Built.Interner.GetOrCreateUnionType([dog, h.Built.Type("Void")]);
        var value = Local(valueType, "value");
        var property = new Field("Name", h.String, default, DeclarationFragments.Public) { DeclaringType = dog };
        var part = PatternLocal(h.String, "part");
        var whole = PatternLocal(dog, "whole");
        var node = HandBuiltModel.Node();
        var pattern = new PropertyPattern(node, dog,
            [new PropertySubpattern(node, "Name", new CatchAllPattern(node, h.String, part), h.String, new FieldResult(property, dog, []))],
            whole, explicitlyTyped ? new TypeTestPattern(node, dog, null) : null);
        var body = HandBuiltModel.Block(
            Give(value, new NewExpression(node, dog, [], null, [], [])),
            new IfStatement(new IsPatternExpression(node, Read(value.Local), pattern, h.Bool),
                HandBuiltModel.Block(Give(Local(dog, "kept"), Read(whole)), Give(Local(h.String, "piece"), Read(part))),
                HandBuiltModel.Block(Give(Local(h.Int, "failed"), h.Literal(42))), conditionBinds: true));
        var graph = FlowGraphBuilder.Build(body);
        var solution = FlowSolution<int>.Solve(graph, new BindCount(), 0);
        var atRead = new List<int>();
        var atElse = new List<int>();

        solution.Replay((state, step) =>
        {
            if(step.Node is LocalReferenceExpression { Local.Name: "whole" or "part" })
            {
                atRead.Add(state);
            }
            else if(IsLiteral(step.Node, 42))
            {
                atElse.Add(state);
            }
        });

        Assert.Equal([2, 2], atRead);
        Assert.Equal([0], atElse);
    }

    [Fact]
    public void AReturnEndsItsPathAndAJoinContinuesTheOthers()
    {
        var body = HandBuiltModel.Block(If(Local(h.Bool, "flag"), new ReturnStatement(null, null)),
            Print(h.Literal(41)), new ReturnStatement(null, null), Print(h.Literal(42)));
        var graph = FlowGraphBuilder.Build(body);
        var solution = FlowSolution<int>.Solve(graph, new BindCount(), 0);
        var first = graph.Blocks.Single(block => block.Steps.Any(step => IsLiteral(step.Node, 41)));
        var second = graph.Blocks.Single(block => block.Steps.Any(step => IsLiteral(step.Node, 42)));

        Assert.True(solution.Reaches(first));
        Assert.False(solution.Reaches(second));
        Assert.True(solution.ReachesExit);
    }

    private Block Body(string form)
    {
        var node = HandBuiltModel.Node();
        var flag = Local(h.Bool, "flag");
        var union = Assert.IsType<UnionType>(h.Built.Interner.GetOrCreateUnionType([h.Int, h.String]));
        var mixed = Local(union, "mixed");

        var array = (ConstructedType)h.Sequence(length: 2);
        var erased = h.Built.Interner.GetOrCreateConstructedType(array.Definition,
            [h.Int, h.Built.Interner.GetOrCreateUnknownValue(h.Int)]);
        var items = Local(erased, "items");
        var initializer = new ArrayLiteralExpression(node, h.Int, [h.Literal(1), h.Literal(2)], array) { IsTargetTyped = true };

        switch(form)
        {
            case "if and assignment":
                var x = Local(h.Int, "x");
                return withPreamble(new LocalDeclarationStatement(x.Local, null),
                    new IfStatement(flag, HandBuiltModel.Block(Evaluate(Assign(x, h.Literal(1)))),
                        HandBuiltModel.Block(Evaluate(Assign(Read(x.Local), h.Literal(2))))), Print(Read(x.Local)));
            case "short circuit with binding":
                return withPreamble(Need(h.And(flag, new IsPatternExpression(node, mixed,
                    new TypeTestPattern(node, h.Int, PatternLocal(h.Int, "k"), h.Int) { UnionInput = union }, h.Bool)), h.Bool));
            case "guarded switch":
                var i = PatternLocal(h.Int, "i");
                var s = PatternLocal(h.String, "s");
                var text = h.Built.Type("String");
                var length = new Property("Length", h.Int, DeclarationFragments.Public with { IsIntrinsic = true, IsPure = true })
                {
                    DeclaringType = text,
                    Getter = new PropertyAccessor { IsAuto = true },
                };
                text.PropertiesList.Add(length);
                var lengthAccess = new MemberAccessExpression(node, Read(s), length.Name, length.Type,
                    member: new PropertyResult(length, text, []));
                return withPreamble(Need(new SwitchExpression(node, mixed,
                    [
                        new SwitchArm(node, new TypeTestPattern(node, h.Int, i, h.Int) { UnionInput = union },
                            h.Binary(Read(i), BinaryOperatorKind.GreaterThan, h.Literal(0)), Read(i)),
                        new SwitchArm(node, new TypeTestPattern(node, h.String, s, h.String) { UnionInput = union }, null, lengthAccess),
                        new SwitchArm(node, new CatchAllPattern(node, mixed.Type, null), null, h.Literal(0)),
                    ], h.Int), h.Int));
            case "void coalescing":
                var absent = h.Built.Type("Void");
                var optional = Local(h.Built.Interner.GetOrCreateUnionType([h.Int, absent]), "o");
                return withPreamble(Give(optional, new VoidLiteralExpression(node, VoidReading.Absence, optional.Type)),
                    Need(new CoalesceExpression(node, Read(optional.Local), h.Literal(1), h.Int), h.Int));
            case "while and foreach":
                var item = new LocalVariable("item", h.Int) { IsIterationVariable = true };
                var inner = new ForEachStatement(item, Read(items.Local), HandBuiltModel.Block(
                    If(h.Binary(Read(item), BinaryOperatorKind.GreaterThan, h.Literal(1)), new BreakStatement())));
                return withPreamble(new WhileStatement(flag,
                    HandBuiltModel.Block(inner, Evaluate(Assign(Read(flag.Local), h.Literal(false))))));
            case "for":
                var index = Local(h.Int, "i");
                return withPreamble(new ForStatement(Give(index, h.Literal(0)),
                    h.Binary(Read(index.Local), BinaryOperatorKind.LessThan, h.Literal(2)),
                    Assign(Read(index.Local), h.Binary(Read(index.Local), BinaryOperatorKind.Add, h.Literal(1), h.Int)),
                    HandBuiltModel.Block(Print(Read(index.Local)))));
            case "lambda":
                var lambdaType = h.Built.Interner.GetOrCreateFunctionType([h.Int], h.Int);
                var target = Local(lambdaType, "f");
                var y = new LocalVariable("y", h.Int);
                var lambda = new LambdaExpression(node, [y], null, NestedBody(y, BinaryOperatorKind.Add, 1), false, lambdaType);
                return withPreamble(Give(target, lambda), Print(new InvocationExpression(node, Read(target.Local), [h.Literal(1)], h.Int, null, [h.Int])));
            case "local function":
                var parameter = new Parameter("x", h.Int);
                var argument = new LocalVariable("x", h.Int) { Parameter = parameter };
                var method = new Method("Twice", h.Int, [parameter], default) { Body = NestedBody(argument, BinaryOperatorKind.Multiply, 2) };
                return withPreamble(new LocalFunctionStatement(method, [argument]),
                    Print(new InvocationExpression(node, new MethodReferenceExpression(node, method), [h.Literal(1)], h.Int, method, [h.Int])));
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }

        Block withPreamble(params Statement[] statements)
        {
            return HandBuiltModel.Block([Give(flag, h.Literal(true)), Give(mixed, h.Literal(1)), Give(items, initializer), .. statements]);
        }
    }

    private Block NestedBody(LocalVariable parameter, BinaryOperatorKind operation, int right)
    {
        var z = Local(h.Int, "z");
        return HandBuiltModel.Block(Give(z, h.Binary(Read(parameter), operation, h.Literal(right), h.Int)), new ReturnStatement(Read(z.Local), h.Int));
    }

    private ExpressionStatement Print(Expression expression)
    {
        var node = HandBuiltModel.Node();
        var callee = new MemberAccessExpression(node, new TypeReferenceExpression(node, writeLine.DeclaringType!),
            writeLine.Name, writeLine.ReturnType, member: new MethodGroupResult([writeLine]));
        return Evaluate(new InvocationExpression(node, callee, [expression], writeLine.ReturnType, writeLine, [h.Int]));
    }

    private static LocalVariable PatternLocal(IMistType type, string name)
    {
        return new LocalVariable(name, type) { IsPatternBound = true };
    }

    private static bool IsLiteral(object node, long value)
    {
        return node is LiteralExpression { Value: IConvertible constant and not string and not bool }
            && Convert.ToInt64(constant, System.Globalization.CultureInfo.InvariantCulture) == value;
    }

    private static bool IsAssignmentTarget(Block body, Expression expression)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>().Any(assignment =>
            ReferenceEquals(assignment.Target, expression) && !assignment.IsCoalescing);
    }

    private sealed class BindCount : IFlowLattice<int>
    {
        public int Join(int left, int right)
        {
            return Math.Min(left, right);
        }

        public bool Same(int left, int right)
        {
            return left == right;
        }

        public int Transfer(int state, FlowStep step)
        {
            return step.Kind == FlowStepKind.Bind ? state + 1 : state;
        }
    }
}