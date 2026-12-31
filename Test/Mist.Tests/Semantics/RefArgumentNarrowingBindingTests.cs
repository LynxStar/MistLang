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
/// A local lent by <c>ref</c>, or through a <c>ref</c> local naming its storage, reads un-narrowed from the lend on, in a loop
/// from the loop's head (ownership-v3 Requirement 7.3).
/// </summary>
[Trait("Tier", "2")]
public sealed class RefArgumentNarrowingBindingTests
{
    private readonly BindingFragments f = new();
    private readonly Method look;

    public RefArgumentNarrowingBindingTests()
    {
        _ = Function("Clear", f.Built.Type("Void"), RefParameter(Optional), new Parameter("m", Int));
        look = Function("Look", f.Built.Type("Void"), new Parameter("v", Optional));
    }

    private IMistType Int => f.Built.Type("Int32");

    private IMistType Optional => f.Built.Interner.GetOrCreateUnionType([Int, f.Built.Type("Void")]);

    [Fact]
    public void ANarrowedLocalLentByRefReadsUnnarrowedFromTheLendOn()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        Narrow("n");

        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Bind("Clear(ref n, m);")).Expression);

        Assert.False(Assert.IsType<LocalReferenceExpression>(call.Arguments[0]).IsNarrowed);
        Assert.Same(Optional, Read("n").Type);
    }

    [Fact]
    public void ANarrowedLocalPassedByValueStaysNarrowed()
    {
        _ = f.Local("n", Optional);
        Narrow("n");

        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(Bind("Look(n);")).Expression);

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

        var branch = Assert.IsType<IfStatement>(Bind("if (Probe(ref n)) { Look(n); }"));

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

        var loop = Assert.IsType<WhileStatement>(Bind("while (going) { Look(n); Clear(ref n, m); }"));

        var first = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(loop.Body.Statements[0]).Expression);
        Assert.Same(Optional, first.Arguments[0].Type);
    }

    [Fact]
    public void ALendThroughARefLocalEndsTheNarrowingOfTheLocalItNames()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        _ = Bind("ref var r = n;");
        Narrow("n");

        _ = Bind("Clear(ref r, m);");

        Assert.Same(Optional, Read("n").Type);
    }

    [Fact]
    public void ALendOfALocalEndsTheNarrowingOfARefLocalNamingIt()
    {
        _ = f.Local("n", Optional);
        _ = f.Local("m", Int);
        _ = Bind("ref var r = n;");
        Narrow("r");

        _ = Bind("Clear(ref n, m);");

        Assert.Same(Optional, Read("r").Type);
    }

    [Fact]
    public void AVoidStoredThroughARefLocalEndsTheNarrowingOfTheLocalItNames()
    {
        _ = f.Local("n", Optional);
        _ = Bind("ref var r = n;");
        Narrow("n");
        Narrow("r");

        _ = Bind("r = void;");

        Assert.Same(Optional, Read("n").Type);
        Assert.Same(Optional, Read("r").Type);
    }

    private void Narrow(string name)
    {
        _ = Bind($"{name} ??= 5;");
        Assert.Same(Int, Read(name).Type);
    }

    private Expression Read(string name)
    {
        return ExpressionBinder.BindExpression(ParsedSyntax.Expression(name), f.Binding, f.Builder);
    }

    private Statement Bind(string text)
    {
        return StatementBinder.BindStatement(ParsedSyntax.Statement(text), f.Binding, f.Builder);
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
}