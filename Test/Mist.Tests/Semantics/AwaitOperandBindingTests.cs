using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AwaitOperandBindingTests
{
    private const string AwaitPath = "Probe/Await.mist";

    [Theory]
    [InlineData("Task<>")]
    [InlineData("ValueTask<>")]
    public void AwaitOfATaskBindsToItsDropAndYieldsTheResult(string kind)
    {
        var f = new BindingFragments();
        var (task, drop) = TaskDefinition(f, "Standard", kind);
        _ = f.Local("pending", f.Built.Interner.GetOrCreateConstructedType(task, [f.Built.Type("Int32")]));

        var syntax = Await("pending");
        var call = Assert.IsType<InvocationExpression>(Bind(f, syntax));

        Assert.Same(drop, call.Method);
        Assert.Same(f.Built.Type("Int32"), call.Type);
        Assert.Same(syntax, call.Node);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Task", "method")]
    [InlineData("Task", "property")]
    [InlineData("ValueTask", "method")]
    [InlineData("ValueTask", "property")]
    public void AwaitOfAClrMemberTypedAsTheTaskAliasDropsThatMemberOnceAndYieldsVoid(string name, string member)
    {
        var f = new BindingFragments();
        var (task, drop) = TaskDefinition(f, "Standard", $"{name}<>");
        var voidType = f.Built.Type("Void");
        var projected = new TypeAlias(name, "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = f.Built.Interner.GetOrCreateConstructedType(task, [voidType]),
        };
        var source = HandBuiltModel.Class("Source");
        _ = f.Local("source", source);
        PostfixSuffixNode suffix;
        if(member == "method")
        {
            _ = BindingFragments.Member(source, "Pending", projected);
            var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
            call.Name = BindingFragments.Token("Pending");
            suffix = call;
        }
        else
        {
            source.PropertiesList.Add(new Property("Pending", projected, DeclarationFragments.Public) { DeclaringType = source, Getter = new PropertyAccessor() });
            var access = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
            access.Name = BindingFragments.Token("Pending");
            suffix = access;
        }

        f.Binding.IsAsyncContext = true;
        var awaited = Assert.IsType<InvocationExpression>(Bind(f, Await("source", suffix)));

        Assert.Same(drop, awaited.Method);
        Assert.Same(voidType, awaited.Type);
        Assert.Empty(awaited.Arguments);
        var operand = TaskResult.Dropped(awaited);
        Assert.NotNull(operand);
        Assert.Same(projected, operand.Type);
        var read = Assert.IsType<MemberAccessExpression>(operand is InvocationExpression started ? started.Receiver : operand);
        _ = Assert.IsType<LocalReferenceExpression>(read.Receiver);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("plain-value", "int")]
    [InlineData("task-lookalike-outside-standard", "Task<int>")]
    public void AwaitOfANonTaskIsRefusedOnceAtTheAwait(string operand, string operandTypeName)
    {
        var f = new BindingFragments();
        var intType = f.Built.Type("Int32");
        IMistType type = operand == "plain-value"
            ? intType
            : f.Built.Interner.GetOrCreateConstructedType(TaskDefinition(f, "Probe", "Task<>").Definition, [intType]);
        _ = f.Local("value", type);

        var syntax = Await("value");
        var error = Assert.IsType<ErrorExpression>(Bind(f, syntax));

        Assert.Same(syntax, error.Node);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0297", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal($"'await' requires a task, but '{operandTypeName}' is not one.", diagnostic.Message);
        Assert.Equal(AwaitPath, diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 13), new LinePosition(1, 14)), diagnostic.Position());
    }

    [Theory]
    [InlineData("unresolved-name", "MIST0296")]
    [InlineData("failed-local", null)]
    public void AwaitOfAValueThatAlreadyFailedAddsNoSecondComplaint(string operand, string? firstComplaint)
    {
        var f = new BindingFragments();
        if(operand == "failed-local")
        {
            _ = f.Local("value", ErrorType.Instance, failed: true);
        }

        var syntax = Await("value");
        var error = Assert.IsType<ErrorExpression>(Bind(f, syntax));

        Assert.Same(syntax, error.Node);
        string[] expected = firstComplaint is null ? [] : [firstComplaint];
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AnErrorTypedValueNothingReportedIsStillRefusedAtTheAwait()
    {
        var f = new BindingFragments();
        _ = f.Local("value", ErrorType.Instance);

        var syntax = Await("value");
        var error = Assert.IsType<ErrorExpression>(Bind(f, syntax));

        Assert.Same(syntax, error.Node);
        Assert.True(error.IsReported);
        var operand = Assert.IsType<LocalReferenceExpression>(Assert.Single(error.Children));
        Assert.False(operand.Local.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0297", diagnostic.Number.Value);
        Assert.Equal(AwaitPath, diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 13), new LinePosition(1, 14)), diagnostic.Position());
    }

    [Fact]
    public void AwaitOfAnUnknownMemberRetainsItsOperandAndDefersTheConsequentComplaint()
    {
        var f = new BindingFragments();
        _ = f.Local("value", UnknownType.Instance);
        var length = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
        length.Name = BindingFragments.Token("Length");

        var syntax = Await("value", length);
        var error = Assert.IsType<ErrorExpression>(Bind(f, syntax));

        Assert.Same(syntax, error.Node);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(error.IsReported);
        var access = Assert.IsType<MemberAccessExpression>(Assert.Single(error.Children));
        Assert.Equal("Length", access.MemberName);
        _ = Assert.IsType<LocalReferenceExpression>(access.Receiver);
        var diagnostic = Assert.IsType<Diagnostic>(error.DeferredDiagnostic);
        Assert.Equal("MIST0297", diagnostic.Number.Value);
        Assert.Equal(AwaitPath, diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 13), new LinePosition(1, 14)), diagnostic.Position());
    }

    [Fact]
    public void AwaitOfAnInvalidBinaryRetainsBothOperandsUntilTheOperatorIsJudged()
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box");
        _ = f.Local("box", box);
        _ = f.Local("number", f.Built.Type("Int32"));
        var sum = MistAstGenerator.MakeAdditive(
            BindingFragments.Expression(BindingFragments.Identifier("box")),
            BindingFragments.Expression(BindingFragments.Identifier("number")));
        var parenthesized = BindingFragments.At<ParenthesizedExpressionPrimaryNode>();
        parenthesized.Inner = sum;
        var location = HandBuiltModel.Node(12, AwaitPath);
        var syntax = new AwaitExpressionUnaryNode
        {
            Span = location.Span,
            Origin = location.Origin,
            Operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = parenthesized } },
        };

        var error = Assert.IsType<ErrorExpression>(Bind(f, syntax));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.False(error.IsReported);
        var binary = Assert.IsType<BinaryExpression>(Assert.Single(error.Children));
        Assert.Same(box, binary.Left.Type);
        Assert.Same(f.Built.Type("Int32"), binary.Right.Type);
        Assert.Equal(BinaryOperatorKind.Add, binary.OperatorKind);
        Assert.Equal("MIST0297", Assert.IsType<Diagnostic>(error.DeferredDiagnostic).Number.Value);
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("async")]
    [InlineData("await")]
    [InlineData("lift")]
    [InlineData("suppress")]
    public void CallContextDeterminesDropOrLift(string use)
    {
        var f = new BindingFragments();
        var (task, drop) = TaskDefinition(f, "Standard", "Task<>");
        f.Register(task);
        var integer = f.Built.Type("Int32");
        var pending = f.Built.Interner.GetOrCreateConstructedType(task, [integer]);
        var helpers = new ClassType("Helpers", "Probe", f.Types, null, null);
        var method = new Method(use == "lift" ? "ComputeSync" : "ComputeAsync", use == "lift" ? integer : pending, [],
            DeclarationFragments.Public with { IsStatic = true, IsAsync = use != "lift" })
        {
            DeclaringType = helpers,
            Scope = new MethodScope(helpers.Scope) { IsStatic = true },
        };
        helpers.MethodsList.Add(method);
        f.Register(helpers);
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token(method.Name);
        var operand = BindingFragments.At<PostfixExpressionUnaryNode>();
        operand.Primary = new PostfixNode { Target = BindingFragments.Identifier("Helpers"), Suffix = [call] };
        UnaryNode syntax = use switch
        {
            "await" => new AwaitExpressionUnaryNode { Operand = operand },
            "lift" or "suppress" => new AsyncExpressionUnaryNode { Operand = operand },
            _ => operand,
        };

        var statement = new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
            {
                Name = BindingFragments.Token("x"),
                Initializer = BindingFragments.Expression(syntax),
            },
        };
        var caller = new Method("Run", use == "async" ? pending : integer, [],
            DeclarationFragments.Public with { IsStatic = true, IsAsync = use == "async" })
        {
            DeclaringType = helpers,
            Scope = new MethodScope(helpers.Scope) { IsStatic = true },
            Body = new Block(new BlockNode { Statements = [statement] }),
        };

        var body = BodyBinder.BindDelegateBody(caller, f.Builder).Body;
        var bound = Assert.IsType<LocalDeclarationStatement>(Assert.Single(body.Statements)).Initializer;

        Assert.Empty(f.Diagnostics.Admitted);
        if(use is "lift" or "suppress")
        {
            var functor = Assert.IsType<AsyncExpression>(bound);
            Assert.Equal(use == "lift", functor.IsLift);
            Assert.Same(pending, functor.Type);
            bound = functor.Operand;
        }
        else if(use != "async")
        {
            var dropped = Assert.IsType<InvocationExpression>(bound);
            Assert.Equal(use == "sync", dropped.IsImplicit);
            Assert.Same(drop, dropped.Method);
            Assert.Same(integer, dropped.Type);
            bound = Assert.IsType<InvocationExpression>(TaskResult.Dropped(dropped));
        }

        var started = Assert.IsType<InvocationExpression>(bound);
        Assert.Same(method, started.Method);
        Assert.Same(method.ReturnType, started.Type);
    }

    [Theory]
    [InlineData("Task<>", false)]
    [InlineData("Task<>", true)]
    [InlineData("ValueTask<>", false)]
    public void AwaitAndWrittenDropUseTheTasksOwnMember(string family, bool written)
    {
        var f = new BindingFragments();
        var (task, drop) = TaskDefinition(f, "Standard", family);
        var integer = f.Built.Type("Int32");
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("t", f.Built.Interner.GetOrCreateConstructedType(task, [integer])));
        f.Binding.IsAsyncContext = family == "ValueTask<>";
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Drop");

        var bound = written ? f.Bind(BindingFragments.Identifier("t"), call) : Bind(f, Await("t"));

        Assert.Empty(f.Diagnostics.Admitted);
        var invocation = Assert.IsType<InvocationExpression>(bound);
        Assert.Same(drop, invocation.Method);
        Assert.True(TaskResult.IsDrop(drop));
        Assert.Same(task, drop.DeclaringType);
        Assert.False(invocation.IsImplicit);
        Assert.Same(integer, invocation.Type);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(TaskResult.Dropped(invocation)).Local);
    }

    private static (ClassType Definition, Method Drop) TaskDefinition(BindingFragments f, string namespaceName, string name)
    {
        var task = namespaceName == "Standard" ? f.Built.Type(name) : new ClassType(name, namespaceName, new Scope(null), null, null);
        var result = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(result);
        var drop = new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = task,
            Scope = task.Scope,
        };
        task.MethodsList.Add(drop);
        return (task, drop);
    }

    private static AwaitExpressionUnaryNode Await(string operand, params PostfixSuffixNode[] suffixes)
    {
        var location = HandBuiltModel.Node(12, AwaitPath);
        var operandNode = BindingFragments.At<PostfixExpressionUnaryNode>();
        operandNode.Primary = new PostfixNode { Target = BindingFragments.Identifier(operand), Suffix = [.. suffixes] };
        return new AwaitExpressionUnaryNode { Span = location.Span, Origin = location.Origin, Operand = operandNode };
    }

    private static Expression Bind(BindingFragments f, AwaitExpressionUnaryNode syntax)
    {
        return ExpressionBinder.BindExpression(BindingFragments.Expression(syntax), f.Binding, f.Builder);
    }
}