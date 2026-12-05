using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A call, a construction and a constructor chain record which arguments were written <c>ref</c> (ownership-v3
/// Requirement 7.6).
/// </summary>
[Trait("Tier", "2")]
public sealed class WrittenRefBindingTests
{
    private readonly BindingFragments f = new();
    private readonly Method clear;

    public WrittenRefBindingTests()
    {
        clear = Function("Clear", f.Built.Type("Void"), RefParameter(Optional), new Parameter("m", Int));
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
}