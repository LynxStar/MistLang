using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

public sealed class BranchAndLoopPortTests
{
    private const string Guard = "nest s1<s0|enter s1|value c|enter s0|boolean|convert c Boolean s1|count s1|learn C True s1|block a s1";

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblyBindsBranchesAndLoops()
    {
        var target = typeof(BranchAndLoopPortTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(BranchBinder).Assembly;
        Assert.All([typeof(BranchBinding), typeof(LoopBinding), typeof(GuardedBlock), typeof(IterationVariable), typeof(IBoundStatement),
            typeof(IGuardSteps), typeof(IForSteps), typeof(IForeachSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("if (c) { a; }", 0, Guard + "|if C a - False")]
    [InlineData("if (c) { a; }", 1, Guard + "|if C a - True")]
    [InlineData("if (c) { a; } else { b; }", 2, Guard + "|nest s2<s0|learn C False s2|block b s2|if C a b True")]
    [InlineData("if (c) { a; } else if (d) { b; } else { e; }", 0,
        Guard + "|nest s2<s0|enter s2|value d|enter s0|boolean|convert d Boolean s2|count s2|learn D True s2|block b s2"
        + "|nest s3<s0|learn D False s3|block e s3|if D b e False|if C a if False")]
    [InlineData("while (c) { a; }", 0, Guard + "|while C a False")]
    [InlineData("while (c) { a; }", 1, Guard + "|while C a True")]
    public void AGuardBindsItsConditionInsideAndEachElseStartsFromTheEnclosingScope(string text, int locals, string expected)
    {
        var steps = new Steps { Locals = locals };

        var bound = ParsedSyntax.Statement(text) switch
        {
            IfStatementStatementNode branch => BranchBinding.BindIf(branch.IfStatement, steps),
            WhileStatementStatementNode loop => BranchBinding.BindWhile(loop.WhileStatement, steps),
            _ => null,
        };

        Assert.Equal(expected, string.Join("|", steps.Events));
        Assert.Same(steps.Last, bound);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("for (;;) { a; }", "nest s1<s0|enter s1|nest s2<s1|block a s2|enter s0|for - - - a")]
    [InlineData("for (i; c; n) { a; }",
        "nest s1<s0|enter s1|value i|evaluate i|value c|boolean|convert c Boolean s1|value n|nest s2<s1|block a s2|enter s0|for i C n a")]
    [InlineData("for (Key k = i;; n) { a; }",
        "nest s1<s0|enter s1|type Key s1|declare k i Key False|value n|nest s2<s1|block a s2|enter s0|for k - n a")]
    [InlineData("for (var k = i; c;) { a; }",
        "nest s1<s0|enter s1|declare k i -|value c|boolean|convert c Boolean s1|nest s2<s1|block a s2|enter s0|for k C - a")]
    [InlineData("for (Key k := i;;) { a; }", "nest s1<s0|enter s1|take|nest s2<s1|block a s2|enter s0|for take - - a")]
    [InlineData("for (var k := i;;) { a; }", "nest s1<s0|enter s1|take|nest s2<s1|block a s2|enter s0|for take - - a")]
    public void AForLoopBindsItsPartsInWrittenOrderInsideOneScopeAndItsBodyInsideAnother(string text, string expected)
    {
        var node = Assert.IsType<ForStatementStatementNode>(ParsedSyntax.Statement(text)).ForStatement;
        var steps = new Steps();

        var bound = LoopBinding.BindFor(node, steps);

        Assert.Equal(expected, string.Join("|", steps.Events));
        Assert.Same(steps.Last, bound);
        Assert.True(steps.Initializer is null || ReferenceEquals(node.Initializer, steps.Initializer));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFormTheGrammarDoesNotHaveIsHandedBackUnsupported()
    {
        var initializer = new Steps();
        var each = new Steps();

        Assert.Same(LoopBinding.Initializer(null!, new Place("s1"), initializer), initializer.Last);
        Assert.Same(LoopBinding.BindForeach(null!, each), each.Last);

        Assert.Equal("unsupported", Assert.Single(initializer.Events));
        Assert.Equal("nest s1<s0|unresolved", string.Join("|", each.Events));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, "TypeIsFailed=False IsFailed=False")]
    [InlineData(true, false, "TypeIsFailed=True IsFailed=False")]
    [InlineData(false, true, "TypeIsFailed=False IsFailed=True")]
    public void AWrittenIterationTypeIsResolvedBeforeTheCollectionAndKeepsTheTwoFailuresApart(bool typeFailed, bool valueFailed, string flags)
    {
        var steps = new Steps { TypeFailed = typeFailed, ValueFailed = valueFailed };

        Assert.Equal(
            $"nest s1<s0|type Key s1|value i|failed|publish x Key {flags} discard=False readonly=True s1"
            + "|nest s2<s1|block a s2|element|convert i Item Key|members|foreach i a", Foreach("foreach (Key x in i) { a; }", steps));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Item", "Sequence", false, false, false, "element|error Item|publish x Item TypeIsFailed=False IsFailed=False")]
    [InlineData(null, "Error", false, false, false, "element|missing|error Error|error Error|failed|publish x Error TypeIsFailed=False IsFailed=False")]
    [InlineData(null, "Error", true, false, false, "element|missing|error Error|error Error|failed|publish x Error TypeIsFailed=False IsFailed=True")]
    [InlineData(null, "Sequence", false, false, false, "element|missing|error Error|error Sequence|rejected|holds|report Sequence|publish x Error TypeIsFailed=False IsFailed=True")]
    [InlineData("Error", "Sequence", false, false, false, "element|error Error|error Sequence|rejected|holds|report Sequence|publish x Error TypeIsFailed=False IsFailed=True")]
    [InlineData("Error", "Sequence", false, true, false, "element|error Error|error Sequence|rejected|publish x Error TypeIsFailed=False IsFailed=True")]
    [InlineData("Error", "Sequence", false, false, true, "element|error Error|error Sequence|rejected|holds|publish x Error TypeIsFailed=False IsFailed=True")]
    public void AnInferredIterationTypeReportsOnlyASequenceThatHasNotFailedYet(
        string? element, string sequence, bool valueFailed, bool rejected, bool holds, string expected)
    {
        var steps = new Steps { Item = element, Sequence = sequence, ValueFailed = valueFailed, Rejected = rejected, Holds = holds };

        var converted = element is null ? "" : $"|convert i {element} {element}";
        Assert.Equal($"nest s1<s0|value i|{expected} discard=False readonly=True s1|nest s2<s1|block a s2|element{converted}|members|foreach i a",
            Foreach("foreach (var x in i) { a; }", steps));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("foreach (Key _ in i) { a; }")]
    [InlineData("foreach (var _ in i) { a; }")]
    public void ADiscardedIterationVariableIsPublishedAsADiscard(string text)
    {
        Assert.Contains("discard=True readonly=True s1", Foreach(text, new Steps()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("if (source is Int32 k && k == k) { k; } else { k; } k;", 2)]
    [InlineData("while (source is Int32 k && k == k) { k; } k;", 1)]
    public void APatternsNameReachesItsConditionAndItsBlockAndNothingElse(string text, int unresolved)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        _ = f.Local("source", f.Built.Interner.GetOrCreateUnionType([integer, f.Built.Type("String")]));
        var enclosing = f.Binding.Scope;

        var bound = ParsedSyntax.Block("{ " + text + " }").Statements
            .Select(statement => StatementBinder.BindStatement(statement, f.Binding, f.Builder)).ToList();

        var (condition, block, binds) = bound[0] switch
        {
            IfStatement branch => (branch.Condition, branch.ThenBranch, branch.ConditionBinds),
            WhileStatement loop => (loop.Condition, loop.Body, loop.ConditionBinds),
            _ => default,
        };
        var and = Assert.IsType<BinaryExpression>(condition);
        var binding = Assert.IsType<IsPatternExpression>(and.Left).Pattern.Binding;
        Assert.True(binds);
        Assert.Same(binding, Assert.IsType<LocalReferenceExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(block.Statements)).Expression).Local);
        Assert.Equal(unresolved, f.Errors().Count(error => error.Number.Value == "MIST0296"));
        Assert.Equal(unresolved, f.Errors().Count());
        Assert.Same(enclosing, f.Binding.Scope);
        Assert.Equal(["source"], f.Scope.Locals.Keys);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("for (Ring<n> k = source;;) { k; }", true)]
    [InlineData("for (var k = source;;) { k; }", false)]
    [InlineData("foreach (Ring<n> k in source) { k; }", true)]
    [InlineData("foreach (var k in source) { k; }", false)]
    public void ALoopKeepsTheCapturesOfItsWrittenTypeAndItsNameStaysInside(string text, bool written)
    {
        var slots = new RuntimeSlotFragments();
        var f = slots.Binding;
        _ = slots.Ring();
        _ = f.Local("n", slots.Int);
        _ = f.Local("source", slots.Int);
        var syntax = ParsedSyntax.Statement(text);

        var loop = StatementBinder.BindStatement(syntax, f.Binding, f.Builder);

        var (captures, local, body) = loop switch
        {
            ForStatement counted => (((LocalDeclarationStatement)counted.Initializer!).Captures, ((LocalDeclarationStatement)counted.Initializer).Local, counted.Body),
            ForEachStatement each => (each.Captures, each.Variable, each.Body),
            _ => default,
        };
        Assert.Equal(written ? ["n"] : [], captures.Select(capture => capture.Name));
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(body.Statements)).Expression).Local);
        Assert.Equal(loop is ForEachStatement, local.IsIterationVariable);
        Assert.Equal(loop is ForEachStatement, local.IsReadonly);
        Assert.Same(Assert.Single(syntax.Children()), loop is ForEachStatement ? local.DeclarationNode : Assert.IsType<ForStatementStatementNode>(syntax).ForStatement);
        Assert.Same(f.Scope, f.Binding.Scope);
        Assert.Equal(["n", "source"], f.Scope.Locals.Keys.Order());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("foreach (var k in missing) { k; }", "MIST0296", false)]
    [InlineData("foreach (Missing k in source) { k; }", "MIST0298", true)]
    [InlineData("foreach (var k in source) { k; }", "MIST0373", false)]
    public void AFailedLoopFailsItsVariableWithOneReport(string text, string number, bool typeFailed)
    {
        var f = new BindingFragments();
        _ = f.Local("source", f.Built.Type("Int32"));

        var loop = Assert.IsType<ForEachStatement>(StatementBinder.BindStatement(ParsedSyntax.Statement(text), f.Binding, f.Builder));

        Assert.True(loop.Variable.IsFailed);
        Assert.Equal(typeFailed, loop.Variable.TypeIsFailed);
        Assert.Equal(number, Assert.Single(f.Errors()).Number.Value);
    }

    private static string Foreach(string text, Steps steps)
    {
        var node = Assert.IsType<ForeachStatementStatementNode>(ParsedSyntax.Statement(text)).ForeachStatement;
        Assert.Same(LoopBinding.BindForeach(node, steps), steps.Last);
        Assert.Same(node, steps.Loop);
        return string.Join("|", steps.Events);
    }

    private sealed class Place(string name) : IClosingScope
    {
        public string Name { get; } = name;
    }

    private sealed class Value(string label, IMistType type) : IFailureValue
    {
        public string Label { get; } = label;

        public IMistType Type { get; } = type;
    }

    private sealed class Bound(string label) : IBoundStatement
    {
        public string Label { get; } = label;
    }

    private sealed class Steps : IGuardSteps, IForSteps, IForeachSteps
    {
        private readonly Dictionary<string, IMistType> types = [];
        private IClosingScope current = new Place("s0");
        private int scopes;

        public int Locals { get; init; }
        public bool TypeFailed { get; init; }
        public bool ValueFailed { get; init; }
        public bool Rejected { get; init; }
        public bool Holds { get; init; }
        public string? Item { get; init; } = "Item";
        public string Sequence { get; init; } = "Sequence";
        public List<string> Events { get; } = [];
        public IBoundStatement? Last { get; private set; }
        public SyntaxNode? Initializer { get; private set; }
        public ForeachStatementNode? Loop { get; private set; }

        public IMistType BooleanType()
        {
            Events.Add("boolean");
            return Type("Boolean");
        }

        public IFailureValue ConvertDeclared(IFailureValue value, IMistType target, IClosingScope scope)
        {
            Events.Add($"convert {Label(value)} {target.Name} {Name(scope)}");
            return new Value(Label(value).ToUpperInvariant(), target);
        }

        public IClosingScope CurrentScope()
        {
            return current;
        }

        public void EnterScope(IClosingScope scope)
        {
            Events.Add($"enter {Name(scope)}");
            current = scope;
        }

        public IClosingScope NestedScope(IClosingScope parent)
        {
            var nested = new Place($"s{++scopes}");
            Events.Add($"nest {nested.Name}<{Name(parent)}");
            return nested;
        }

        public IFailureValue BindValue(ExpressionNode node)
        {
            Events.Add($"value {Leaf(node)}");
            return new Value(Leaf(node), Type(Sequence));
        }

        public IBoundStatement BindBlock(BlockNode node, IClosingScope scope)
        {
            var label = Leaf(Assert.Single(node.Statements));
            return Record($"block {label} {Name(scope)}", label);
        }

        public int LocalCount(IClosingScope scope)
        {
            Events.Add($"count {Name(scope)}");
            return Locals;
        }

        public void Learn(IClosingScope scope, IFailureValue condition, bool holds)
        {
            Events.Add($"learn {Label(condition)} {holds} {Name(scope)}");
        }

        public IBoundStatement CompleteIf(GuardedBlock guarded, IBoundStatement? elseBranch)
        {
            return Record($"if {Label(guarded.Condition)} {Label(guarded.Body)} {Label(elseBranch)} {guarded.ConditionBinds}", "if");
        }

        public IBoundStatement CompleteWhile(GuardedBlock guarded)
        {
            return Record($"while {Label(guarded.Condition)} {Label(guarded.Body)} {guarded.ConditionBinds}", "while");
        }

        public TypeResolution ResolveType(TypeReferenceNode node, IClosingScope scope)
        {
            Events.Add($"type Key {Name(scope)}");
            return new TypeResolution(Type("Key"), TypeFailed);
        }

        public IBoundStatement Declare(SyntaxNode node, Token name, ExpressionNode initializer, TypeResolution? declared)
        {
            Initializer = node;
            return Record($"declare {name.Lexeme} {Leaf(initializer)} {(declared is { } type ? $"{type.Type.Name} {type.IsFailed}" : "-")}", name.Lexeme);
        }

        public IBoundStatement Take(ForInitializerNode node)
        {
            Initializer = node;
            return Record("take", "take");
        }

        public IBoundStatement Evaluate(IFailureValue value)
        {
            return Record($"evaluate {Label(value)}", Label(value));
        }

        public IBoundStatement Unsupported(ForInitializerNode node)
        {
            Initializer = node;
            return Record("unsupported", "unsupported");
        }

        public IBoundStatement CompleteFor(IBoundStatement? initializer, IFailureValue? condition, IFailureValue? iterator, IBoundStatement body)
        {
            return Record($"for {Label(initializer)} {Label(condition)} {Label(iterator)} {Label(body)}", "for");
        }

        public bool Failed(IFailureValue value)
        {
            Events.Add("failed");
            return ValueFailed;
        }

        public bool HoldsFailure(IFailureValue value)
        {
            Events.Add("holds");
            return Holds;
        }

        public bool IsRejected(IMistType subject)
        {
            Assert.Same(Type(Sequence), subject);
            Events.Add("rejected");
            return Rejected;
        }

        public bool IsError(IMistType subject)
        {
            Events.Add($"error {subject.Name}");
            return subject.Name == "Error";
        }

        public IMistType MissingElement()
        {
            Events.Add("missing");
            return Type("Error");
        }

        public IMistType? Element(IMistType collection)
        {
            Assert.Same(Type(Sequence), collection);
            Events.Add("element");
            return Item is null ? null : Type(Item);
        }

        public void ReportNoElement(ExpressionNode node, IMistType collection)
        {
            Assert.Equal("i", Leaf(node));
            Events.Add($"report {collection.Name}");
        }

        public void Publish(ForeachStatementNode node, IterationVariable variable, IClosingScope scope)
        {
            Loop = node;
            Events.Add($"publish {variable.Name.Lexeme} {variable.Type.Name} TypeIsFailed={variable.TypeIsFailed} IsFailed={variable.IsFailed}"
                + $" discard={variable.IsDiscard} readonly={variable.IsReadonly} {Name(scope)}");
        }

        public void ConvertElement(IFailureValue collection, IMistType element, IMistType target)
        {
            Events.Add($"convert {Label(collection)} {element.Name} {target.Name}");
        }

        public void SelectMembers(ForeachStatementNode node, IMistType collection)
        {
            Assert.Same(Loop, node);
            Assert.Same(Type(Sequence), collection);
            Events.Add("members");
        }

        public IBoundStatement CompleteForeach(IFailureValue collection, IBoundStatement body)
        {
            return Record($"foreach {Label(collection)} {Label(body)}", "foreach");
        }

        public IBoundStatement Unresolved(ForeachStatementNode node)
        {
            Loop = node;
            return Record("unresolved", "unresolved");
        }

        private Bound Record(string step, string label)
        {
            Events.Add(step);
            var bound = new Bound(label);
            Last = bound;
            return bound;
        }

        private IMistType Type(string name)
        {
            if(!types.TryGetValue(name, out var type))
            {
                type = HandBuiltModel.Class(name);
                types.Add(name, type);
            }

            return type;
        }

        private static string Name(IClosingScope scope)
        {
            return ((Place)scope).Name;
        }

        private static string Label(IFailureValue? value)
        {
            return value is null ? "-" : ((Value)value).Label;
        }

        private static string Label(IBoundStatement? statement)
        {
            return statement is null ? "-" : ((Bound)statement).Label;
        }

        private static string Leaf(SyntaxNode node)
        {
            var current = node;
            while(current is not IdentifierExpressionPrimaryNode)
            {
                current = Assert.Single(current.Children());
            }

            return ((IdentifierExpressionPrimaryNode)current).Name.Lexeme;
        }
    }
}