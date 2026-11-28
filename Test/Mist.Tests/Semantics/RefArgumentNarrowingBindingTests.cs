using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A call records which arguments were written <c>ref</c> (ownership-v3 Requirement 7.6), and a local lent by <c>ref</c>, or
/// through a <c>ref</c> local naming its storage, reads un-narrowed from the lend on, in a loop from the loop's head (7.3).
/// </summary>
[Trait("Tier", "2")]
public sealed class RefArgumentNarrowingBindingTests
{
    private readonly BindingFragments f = new();
    private readonly Method clear;
    private readonly Method look;

    public RefArgumentNarrowingBindingTests()
    {
        clear = Function("Clear", f.Built.Type("Void"), RefParameter(Optional), new Parameter("m", Int));
        look = Function("Look", f.Built.Type("Void"), new Parameter("v", Optional));
    }

    private IMistType Int => f.Built.Type("Int32");

    private IMistType Optional => f.Built.Interner.GetOrCreateUnionType([Int, f.Built.Type("Void")]);

    [Fact]
    public void ACallRecordsWhichArgumentsWereWrittenRef()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);

        var call = Assert.IsType<InvocationExpression>(f.Bind(BindingFragments.Identifier("Clear"), Invoke(Lent("n"), Value("m"))));
        bool[] written = [true, false];

        Assert.Same(clear, call.Method);
        Assert.Equal(written, call.WrittenRef);
    }

    [Fact]
    public void AConstructionRecordsWhichArgumentsWereWrittenRef()
    {
        var bag = HandBuiltModel.Class("Bag");
        bag.ConstructorsList.Add(new Constructor("Bag", bag, [RefParameter(Optional)], DeclarationFragments.Public) { DeclaringType = bag });
        f.Register(bag);
        _ = f.Local("n", Optional);
        var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>(40);
        creation.Type = BindingFragments.Name("Bag");
        creation.Arguments = new ArgumentListNode { Argument = Lent("n") };

        bool[] written = [true];

        Assert.Equal(written, Assert.IsType<NewExpression>(f.Bind(creation)).WrittenRef);
    }

    [Fact]
    public void AConstructorChainRecordsWhichArgumentsWereWrittenRef()
    {
        var root = HandBuiltModel.Class("Root");
        var leaf = HandBuiltModel.Class("Leaf");
        leaf.BaseType = root;
        var target = new Constructor("Root", root, [RefParameter(Optional), new Parameter("m", Int)], DeclarationFragments.Public) { DeclaringType = root };
        root.ConstructorsList.Add(target);
        var chain = BindingFragments.At<BaseChainConstructorChainNode>(40);
        chain.Arguments = new ArgumentListNode { Argument = Lent("s"), Arguments = [Value("m")] };
        var constructor = new Constructor("Leaf", leaf, [new Parameter("s", Optional), new Parameter("m", Int)], DeclarationFragments.Public)
        {
            DeclaringType = leaf,
            Scope = f.Scope,
            Body = HandBuiltModel.Block(),
            ChainKind = ConstructorChainKind.Base,
            ChainNode = chain,
        };
        leaf.ConstructorsList.Add(constructor);
        bool[] written = [true, false];

        BodyBinder.BindDelegate(constructor, f.Builder);

        Assert.Same(target, constructor.ChainedConstructor);
        Assert.Equal(written, constructor.ChainWrittenRef);
    }

    [Fact]
    public void ANarrowedLocalLentByRefReadsUnnarrowedFromTheLendOn()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        Narrow("n");

        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Bind(Run(Call("Clear", Lent("n"), Value("m"))))).Expression);

        Assert.False(Assert.IsType<LocalReferenceExpression>(call.Arguments[0]).IsNarrowed);
        Assert.Same(Optional, Read("n").Type);
    }

    [Fact]
    public void ANarrowedLocalPassedByValueStaysNarrowed()
    {
        _ = f.Local("n", Optional);
        Narrow("n");

        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Bind(Run(Call("Look", Value("n"))))).Expression);

        Assert.Same(look, call.Method);
        Assert.Same(Int, Read("n").Type);
    }

    [Fact]
    public void ALendInAnIfConditionEndsTheNarrowingInTheBranchesAndAfter()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        Narrow("n");
        _ = Function("Probe", f.Built.Type("Boolean"), RefParameter(Optional));

        var branch = Assert.IsType<IfStatement>(Bind(new IfStatementStatementNode
        {
            IfStatement = new IfStatementNode { Condition = Call("Probe", Lent("n")), ThenBranch = new BlockNode { Statements = [Run(Call("Look", Value("n")))] } },
        }));

        var inside = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(branch.ThenBranch.Statements)).Expression);
        f.Scope.Settle();

        Assert.Same(Optional, inside.Arguments[0].Type);
        Assert.Same(Optional, Read("n").Type);
    }

    [Fact]
    public void ALoopWhoseBodyLendsALocalReadsItUnnarrowedAtTheHead()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        _ = f.Local("going", f.Built.Type("Boolean"));
        Narrow("n");

        var loop = Assert.IsType<WhileStatement>(Bind(new WhileStatementStatementNode
        {
            WhileStatement = new WhileStatementNode { Condition = Name("going"), Body = new BlockNode { Statements = [Run(Call("Look", Value("n"))), Run(Call("Clear", Lent("n"), Value("m")))] } },
        }));

        var first = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(loop.Body.Statements[0]).Expression);
        Assert.Same(Optional, first.Arguments[0].Type);
    }

    [Fact]
    public void ALendThroughARefLocalEndsTheNarrowingOfTheLocalItNames()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        _ = Bind(RefLocal("r", "n"));
        Narrow("n");

        _ = Bind(Run(Call("Clear", Lent("r"), Value("m"))));

        Assert.Same(Optional, Read("n").Type);
    }

    [Fact]
    public void ALendOfALocalEndsTheNarrowingOfARefLocalNamingIt()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        _ = Bind(RefLocal("r", "n"));
        Narrow("r");

        _ = Bind(Run(Call("Clear", Lent("n"), Value("m"))));

        Assert.Same(Optional, Read("r").Type);
    }

    [Fact]
    public void AVoidStoredThroughARefLocalEndsTheNarrowingOfTheLocalItNames()
    {
        _ = f.Local("n", Optional);
        _ = Bind(RefLocal("r", "n"));
        Narrow("n");
        Narrow("r");

        _ = Bind(Run(Assign("r", "=", Void())));

        Assert.Same(Optional, Read("n").Type);
        Assert.Same(Optional, Read("r").Type);
    }

    private void Narrow(string name)
    {
        _ = Bind(Run(Assign(name, "??=", Integer())));
        Assert.Same(Int, Read(name).Type);
    }

    private Expression Read(string name)
    {
        return ExpressionBinder.BindExpression(Name(name), f.Binding, f.Builder);
    }

    private Statement Bind(StatementNode node)
    {
        return StatementBinder.BindStatement(node, f.Binding, f.Builder);
    }

    private Method Function(string name, IMistType returns, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], new MemberModifiers()) { Scope = f.Scope };
        f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), method, f.Diagnostics);
        return method;
    }

    private static Parameter RefParameter(IMistType type)
    {
        return new Parameter("p", type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
    }

    private static InvocationSuffixPostfixSuffixNode Invoke(ArgumentNode first, params ArgumentNode[] rest)
    {
        var suffix = BindingFragments.At<InvocationSuffixPostfixSuffixNode>();
        suffix.Arguments = new ArgumentListNode { Argument = first, Arguments = [.. rest] };
        return suffix;
    }

    private static ExpressionNode Call(string name, ArgumentNode first, params ArgumentNode[] rest)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name), Invoke(first, rest));
    }

    private static ExpressionNode Name(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }

    private static RefArgumentArgumentNode Lent(string name)
    {
        return new RefArgumentArgumentNode { Expression = Name(name) };
    }

    private static ValueArgumentArgumentNode Value(string name)
    {
        return new ValueArgumentArgumentNode { Expression = Name(name) };
    }

    private static StatementNode Run(ExpressionNode expression)
    {
        return new ExpressionStatementStatementNode { ExpressionStatement = new ExpressionStatementNode { Expression = expression } };
    }

    private static StatementNode RefLocal(string name, string referent)
    {
        return new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
            {
                Name = BindingFragments.Token(name),
                Initializer = Name(referent),
                OwnershipSpecifier = new RefSpecifierOwnershipSpecifierNode(),
            },
        };
    }

    private static ExpressionNode Assign(string local, string op, ExpressionNode value)
    {
        var assignment = Name(local).AsAssignmentOrNull()!;
        assignment.Group0 = new AssignmentNodeGroup0 { Operator = BindingFragments.Token(op), Value = value };
        return new AssignmentFormExpressionNode { Assignment = assignment };
    }

    private static ExpressionNode Integer()
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token("5");
        return BindingFragments.Expression(literal);
    }

    private static ExpressionNode Void()
    {
        var node = BindingFragments.At<TypeLiteralExpressionPrimaryNode>();
        node.TypeRef = new TypeReferenceNode { First = new VoidSingleTypeRefSingleTypeRefNode() };
        return BindingFragments.Expression(node);
    }
}