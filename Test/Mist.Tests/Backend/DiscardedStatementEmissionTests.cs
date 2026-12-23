using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DiscardedStatementEmissionTests
{
    private readonly LifetimeFragments f = new();

    private readonly LocalVariable n;

    public DiscardedStatementEmissionTests()
    {
        n = f.Local("n", f.Int32);
    }

    [Fact]
    public void APropertyReadWrittenAsAStatement_IsAssignedToTheDiscard()
    {
        var owner = HandBuiltModel.Class("C");
        var property = new Property("P", f.Int32, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(f.Local("c", owner)), "P", f.Int32, member: new PropertyResult(property, owner, []));

        Assert.Contains("_ = c.P;", Emitted(read), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallOrAnAssignmentWrittenAsAStatement_KeepsItsBareForm()
    {
        Assert.DoesNotContain("_ =", Emitted(f.Call(f.Risky)), StringComparison.Ordinal);
        Assert.DoesNotContain("_ =", Emitted(LifetimeFragments.Assign(n, HandBuiltModel.Literal(f.Int32, 2L))), StringComparison.Ordinal);
    }

    [Fact]
    public void ACastOverAValueThatEndsAtTheStatement_StillEndsThere()
    {
        var emitted = Emitted(new CastExpression(HandBuiltModel.Node(), f.Call(f.Make), f.Token, [], f.Token));

        Assert.Contains("MistOwnership.Ended(", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("_ =", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local", "_ = n;")]
    [InlineData("sum", "_ = n + 1;")]
    [InlineData("cast", "_ = ((long)(n));")]
    [InlineData("cast-call", "_ = ((long)(Sink.Risky()));")]
    [InlineData("lambda", "_ = (System.Func<int>)(() => n);")]
    [InlineData("clone-as-itself", "_ = s;")]
    public void AValueWrittenAsAStatement_IsAssignedToTheDiscard(string form, string expected)
    {
        Assert.Contains(expected, Emitted(Written(form)), StringComparison.Ordinal);
    }

    [Fact]
    public void AForLoopsValueClauses_AreAssignedToTheDiscard()
    {
        var loop = new ForStatement(LifetimeFragments.Run(Written("local")), f.Condition(), Written("sum"), HandBuiltModel.Block());

        Assert.Contains("for (_ = n; flag; _ = n + 1)", LifetimeFragments.Emitted(HandBuiltModel.Block(loop)), StringComparison.Ordinal);
    }

    private Expression Written(string form)
    {
        var read = LifetimeFragments.Ref(n);
        var wide = f.Model.Type("Int64");
        var text = new ClassType("String", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var clone = new Method("Clone", text, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = text };
        return form switch
        {
            "local" => read,
            "sum" => new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Int32),
            "cast" => new CastExpression(HandBuiltModel.Node(), read, wide, [], wide),
            "cast-call" => new CastExpression(HandBuiltModel.Node(), f.Call(f.Risky), wide, [], wide),
            "lambda" => new LambdaExpression(HandBuiltModel.Node(), [], read, null, false, new FunctionType([], f.Int32)),
            _ => new InvocationExpression(HandBuiltModel.Node(),
                new MemberAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(f.Local("s", text)), "Clone", text), [], text, clone, []),
        };
    }

    private static string Emitted(Expression statement)
    {
        return LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Run(statement)));
    }
}