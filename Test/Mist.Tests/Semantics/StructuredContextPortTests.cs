using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

public sealed class StructuredContextPortTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblyBindsContexts()
    {
        var target = typeof(StructuredContextPortTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ContextBinder).Assembly;
        Assert.All([typeof(StructuredContextBinding), typeof(ContextDeclaration), typeof(IContextSteps), typeof(IKeyedSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("with var a = v;", false, false, "bind - False|scope|failed|publish a Value False|body|complete -")]
    [InlineData("with var a = v;", false, true, "bind - False|scope|failed|publish a Value True|body|complete -")]
    [InlineData("with Key a = v;", false, false, "key|bind Key False|admit Key|convert Key|scope|failed|publish a Key False|body|complete Key")]
    [InlineData("with Key a = v;", false, true, "key|bind Key False|admit Key|convert Key|scope|failed|publish a Key True|body|complete Key")]
    [InlineData("with Key a = v;", true, false, "key|bind Key True|admit Key|convert Key|scope|publish a Key True|body|complete Key")]
    [InlineData("with Key _ = v;", true, false, "key|bind Key True|admit Key|convert Key|scope|body|complete Key")]
    [InlineData("with v;", false, true, "bind - False|scope|body|complete -")]
    public void ATailFormResolvesItsKeyThenItsValueThenItsNameThenItsBody(string text, bool keyFailed, bool valueFailed, string expected)
    {
        var node = ParsedSyntax.Statement(text);
        var enclosing = ParsedSyntax.Block("{ }");
        StatementNode[] rest = [ParsedSyntax.Statement("rest;")];
        var steps = new Steps(keyFailed, valueFailed);
        var declaration = Assert.NotNull(StructuredContextBinding.Tail(node));

        var bound = StructuredContextBinding.Bind(declaration, enclosing, rest, steps);

        Assert.Equal(expected, string.Join("|", steps.Events));
        Assert.Same(steps.Statement, bound);
        Assert.Same(enclosing, steps.BodyNode);
        Assert.Same(rest, steps.Body);
        Assert.Same(Assert.Single(node.Children()), steps.Node);
        Assert.Equal("v", Assert.IsType<IdentifierExpressionPrimaryNode>(Primary(steps.Initializer!)).Name.Lexeme);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AVariableBlockBindsItsWrittenStatementsUnderItsName()
    {
        var node = Assert.IsType<WithVarBlockStatementStatementNode>(ParsedSyntax.Statement("with (var a = v) { inner; }")).WithVarBlockStatement;
        var steps = new Steps(false, false);

        var bound = StructuredContextBinding.VariableBlock(node, steps);

        Assert.Equal("bind - False|scope|failed|publish a Value False|body|complete -", string.Join("|", steps.Events));
        Assert.Same(steps.Statement, bound);
        Assert.Same(node.Body, steps.BodyNode);
        Assert.Same(Assert.Single(node.Body.Statements), Assert.Single(steps.Body!));
        Assert.Same(node, steps.Node);
        Assert.Same(node.Initializer, steps.Initializer);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void APlainBlockBindsItsValueUnderTheTargetInForceAndNamesNoDeclaration()
    {
        var node = Assert.IsType<WithBlockStatementStatementNode>(ParsedSyntax.Statement("with (v) { inner; }")).WithBlockStatement;
        var steps = new Steps(false, false);

        var bound = StructuredContextBinding.Block(node, steps);

        Assert.Equal("value|block|complete -", string.Join("|", steps.Events));
        Assert.Same(steps.Statement, bound);
        Assert.Same(node.Body, steps.BodyNode);
        Assert.Null(steps.Node);
        Assert.Same(node.Expression, steps.Initializer);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("with (v) { }")]
    [InlineData("with (var a = v) { }")]
    [InlineData("var a = v;")]
    [InlineData("{ }")]
    public void AnyOtherStatementLeavesTheListToItsBlock(string text)
    {
        Assert.Null(StructuredContextBinding.Tail(ParsedSyntax.Statement(text)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("with Missing a = source;", "MIST0298")]
    [InlineData("with var a = missing;", "MIST0296")]
    public void AFailedKeyOrValueFailsThePublishedLocalWithoutASecondReport(string head, string number)
    {
        var f = new BindingFragments();
        _ = f.Local("source", f.Built.Type("Int32"));

        var scope = Assert.IsType<WithBlockStatement>(Assert.Single(f.BindStatements($"{head} Int32 read = a;").Statements));

        var local = Assert.IsType<LocalVariable>(scope.Binding);
        Assert.True(local.IsFailed);
        Assert.True(local.IsContextBound);
        Assert.Same(scope.Value, local.FailureSource);
        Assert.Same(scope.KeyType, local.Type);
        Assert.Equal(number, Assert.Single(f.Errors()).Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheValueReadsTheOuterNameThatTheTailShadowsAndOnlyAWrittenKeyConvertsIt()
    {
        var f = new BindingFragments();
        var narrow = HandBuiltModel.Class("Narrow");
        var wide = HandBuiltModel.Class("Wide");
        _ = HandBuiltModel.Conversion(wide, narrow, wide);
        f.Register(narrow);
        f.Register(wide);
        var outer = Assert.IsType<LocalReferenceExpression>(f.Local("a", narrow)).Local;

        var first = Assert.IsType<WithBlockStatement>(Assert.Single(f.BindStatements("with var a = a; with Wide a = a; a;").Statements));

        Assert.Same(outer, Assert.IsType<LocalReferenceExpression>(first.Value).Local);
        Assert.Same(narrow, first.KeyType);
        var second = Assert.IsType<WithBlockStatement>(Assert.Single(first.Body.Statements));
        var converted = Assert.IsType<ImplicitConversionExpression>(second.Value);
        Assert.Same(first.Binding, Assert.IsType<LocalReferenceExpression>(converted.Operand).Local);
        Assert.Same(wide, second.KeyType);
        Assert.Same(wide, second.Binding!.Type);
        var read = Assert.IsType<ExpressionStatement>(Assert.Single(second.Body.Statements));
        Assert.Same(second.Binding, Assert.IsType<LocalReferenceExpression>(read.Expression).Local);
        Assert.Equal(["a"], f.Scope.Locals.Keys);
        Assert.Empty(f.Errors());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("with Ring<n> a = source;", true)]
    [InlineData("with Ring<n> _ = source;", true)]
    [InlineData("with var a = source;", false)]
    public void TheStatementKeepsTheCapturesOfItsWrittenKeyAndRestoresTheTarget(string text, bool written)
    {
        var slots = new RuntimeSlotFragments();
        var f = slots.Binding;
        var ring = slots.Ring();
        _ = f.Local("n", slots.Int);
        _ = f.Local("source", slots.Int);
        var node = ParsedSyntax.Statement(text);
        using var outer = f.Binding.PushTargetType(ring, isFailed: true);

        var scope = Assert.IsType<WithBlockStatement>(StatementBinder.BindWithDeclaration(ParsedSyntax.Block("{ }"), node, [], f.Binding, f.Builder));

        Assert.Equal(written ? ["n"] : [], scope.Captures.Select(capture => capture.Name));
        var argument = (scope.KeyType as ConstructedType)?.TypeArguments.Single();
        Assert.Same(scope.Captures.SingleOrDefault()?.Value, argument);
        Assert.Same(Assert.Single(node.Children()), scope.DeclarationNode);
        Assert.Same(ring, f.Binding.TargetType);
        Assert.True(f.Binding.TargetTypeIsFailed);
        Assert.Empty(f.Errors());
    }

    private static PrimaryNode Primary(ExpressionNode node)
    {
        SyntaxNode current = node;
        while(current is not PrimaryNode)
        {
            current = Assert.Single(current.Children());
        }

        return (PrimaryNode)current;
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type { get; } = type;
    }

    private sealed class Steps(bool keyFailed, bool valueFailed) : IContextSteps
    {
        private readonly IMistType key = HandBuiltModel.Class("Key");
        private readonly Value initial = new(HandBuiltModel.Class("Value"));
        private readonly Value admitted = new(HandBuiltModel.Class("Admitted"));
        private readonly Value converted = new(HandBuiltModel.Class("Converted"));
        private readonly object body = new();
        private bool keyed;

        public List<string> Events { get; } = [];
        public object Statement { get; } = new();
        public SyntaxNode? Node { get; private set; }
        public ExpressionNode? Initializer { get; private set; }
        public BlockNode? BodyNode { get; private set; }
        public IReadOnlyList<StatementNode>? Body { get; private set; }

        private Value Final => keyed ? converted : initial;

        public IFailureValue BindInitializer(ExpressionNode node, IMistType? target, bool targetFailed)
        {
            Events.Add($"bind {target?.Name ?? "-"} {targetFailed}");
            Initializer = node;
            keyed = target is not null;
            return initial;
        }

        public IFailureValue Admit(IFailureValue value, IMistType key)
        {
            Assert.Same(initial, value);
            Events.Add($"admit {key.Name}");
            return admitted;
        }

        public IFailureValue Convert(IFailureValue value, IMistType key)
        {
            Assert.Same(admitted, value);
            Events.Add($"convert {key.Name}");
            return converted;
        }

        public TypeResolution ResolveKey(TypeReferenceNode node)
        {
            Events.Add("key");
            return new TypeResolution(key, keyFailed);
        }

        public IFailureValue BindValue(ExpressionNode node)
        {
            Events.Add("value");
            Initializer = node;
            return initial;
        }

        public bool Failed(IFailureValue value)
        {
            Assert.Same(Final, value);
            Events.Add("failed");
            return valueFailed;
        }

        public void OpenScope()
        {
            Events.Add("scope");
        }

        public void Publish(SyntaxNode node, Token name, IMistType localType, bool isFailed, IFailureValue source)
        {
            Assert.Same(Final, source);
            Events.Add($"publish {name.Lexeme} {localType.Name} {isFailed}");
            Node = node;
        }

        public object BindBody(BlockNode node, IReadOnlyList<StatementNode> statements)
        {
            Events.Add("body");
            BodyNode = node;
            Body = statements;
            return body;
        }

        public object BindBlock(BlockNode node)
        {
            Events.Add("block");
            BodyNode = node;
            return body;
        }

        public object Complete(SyntaxNode? node, IFailureValue value, IMistType? key, object body)
        {
            Assert.Same(this.body, body);
            Assert.Same(Final, value);
            Assert.True(Node is null || ReferenceEquals(Node, node));
            Events.Add($"complete {key?.Name ?? "-"}");
            Node = node;
            return Statement;
        }
    }
}