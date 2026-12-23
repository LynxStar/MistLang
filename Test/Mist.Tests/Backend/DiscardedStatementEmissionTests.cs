using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARelevantValueAGetterMakes_EndsAtTheStatement(bool hidden)
    {
        var emitted = Emitted(ReadOf(f.Shared, hidden));

        Assert.Contains("MistOwnership.Ended(c.P", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("_ =", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATaskAGetterStarts_IsHeldAndCompletedAtTheEndOfTheScope(bool hidden)
    {
        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Run(ReadOf(f.Task, hidden)), LifetimeFragments.Run(f.Call(f.Risky))));

        Assert.Matches(@"(?s)var (\w+) = c\.P;.*try.*Sink\.Risky\(\);.*finally.*\1", emitted);
    }

    [Theory]
    [InlineData("relevant", false, true)]
    [InlineData("relevant", true, false)]
    [InlineData("task", false, true)]
    [InlineData("task", true, false)]
    public void AVoidLambdaOverARead_EndsTheValueOnlyWhenItsGetterMadeIt(string kind, bool held, bool ends)
    {
        var read = ReadOf(kind == "task" ? f.Task : f.Shared, hidden: false, held);
        var emitted = Emitted(new LambdaExpression(HandBuiltModel.Node(), [], read, null, false, new FunctionType([], f.Void)));

        Assert.Contains("c.P", emitted, StringComparison.Ordinal);
        Assert.Equal(ends, emitted.Contains("MistOwnership.Ended(c.P", StringComparison.Ordinal));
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

    private Expression ReadOf(IMistType type, bool hidden, bool held = false)
    {
        var owner = HandBuiltModel.Class("C");
        Expression made = TaskResult.IsTask(type) ? new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), type, false) : LifetimeFragments.Fresh(type);
        var storage = new Field("held", type, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        var getter = new PropertyAccessor { ExpressionBody = held ? LifetimeFragments.Ref(storage) : made };
        var property = new Property("P", type, new MemberModifiers()) { DeclaringType = owner, Getter = getter };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(f.Local("c", owner)), "P", type, member: new PropertyResult(property, owner, []));
        return hidden ? new CastExpression(HandBuiltModel.Node(), read, f.Model.Type("Object"), [], f.Model.Type("Object")) : read;
    }

    private static string Emitted(Expression statement)
    {
        return LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Run(statement)));
    }
}