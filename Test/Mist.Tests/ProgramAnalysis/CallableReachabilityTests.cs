using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CallableReachabilityTests
{
    private readonly CloneFragments f = new();
    private readonly FunctionType callable;
    private readonly FunctionReferenceExpression risky;
    private readonly FunctionReferenceExpression safe;
    private readonly FunctionType callback;

    public CallableReachabilityTests()
    {
        callable = new FunctionType([], f.Int);
        risky = Group("Risky", callable);
        safe = Group("Safe", callable);
        callback = new FunctionType([callable], f.Int);
    }

    [Theory]
    [InlineData(CalleeWrite.LocalFunction, true)]
    [InlineData(CalleeWrite.LocalFunctionThatRestores, true)]
    [InlineData(CalleeWrite.EscapedLambda, true)]
    [InlineData(CalleeWrite.AsyncBlock, true)]
    [InlineData(CalleeWrite.BeforeTheEscape, false)]
    public void AnEscapedClosureObservesACalleesWriteToACapturedLocal(CalleeWrite write, bool reaches)
    {
        var action = new LocalVariable("action", callable);
        var escape = Outside(Lambda(Invoke(action)));
        var body = write == CalleeWrite.LocalFunctionThatRestores
            ? HandBuiltModel.Block(Write(action, risky), Write(action, safe))
            : HandBuiltModel.Block(Write(action, risky));
        var set = new Method("Set", f.Int, [], Public) { Body = body };
        List<Statement> statements = [new LocalDeclarationStatement(action, safe)];
        statements.AddRange(write switch
        {
            CalleeWrite.EscapedLambda => [escape, Outside(Lambda(body))],
            CalleeWrite.AsyncBlock => [escape, new ExpressionStatement(new AsyncBlockExpression(HandBuiltModel.Node(), body, f.Int, isValueTask: false))],
            CalleeWrite.BeforeTheEscape =>
                [new LocalFunctionStatement(set, []), new ExpressionStatement(Call(set, null, 0)), Write(action, safe), escape],
            _ => [new LocalFunctionStatement(set, []), escape, new ExpressionStatement(Call(set, null, 0))],
        });

        var invoked = Invoked([.. statements]);

        Assert.Contains(safe, invoked);
        Assert.Equal(reaches, invoked.Contains(risky));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void AReenteredNestedCallKeepsTheArgumentItsEscapedClosureHolds(bool again, bool escapes)
    {
        var action = new LocalVariable("action", callback);
        var input = new LocalVariable("input", callable);
        var forwarded = new LocalVariable("forwarded", callable);
        var helper = new Method("Helper", f.Int, [new Parameter(input.Name, callable)], Public)
        {
            Body = escapes ? HandBuiltModel.Block(Outside(Lambda(Invoke(action, Ref(input))))) : HandBuiltModel.Block(),
        };
        var relay = new Method("Relay", f.Int, [new Parameter(forwarded.Name, callable)], Public)
        {
            Body = HandBuiltModel.Block(new ExpressionStatement(Call(helper, null, 0, Ref(forwarded)))),
        };
        List<Statement> statements =
        [
            new LocalDeclarationStatement(action, Callback(invokes: false)),
            new LocalFunctionStatement(helper, [input]),
            new LocalFunctionStatement(relay, [forwarded]),
            new ExpressionStatement(Call(relay, null, 0, risky)),
        ];
        if(again)
        {
            statements.Add(new ExpressionStatement(Call(relay, null, 0, safe)));
        }

        statements.Add(Write(action, Callback(invokes: true)));

        var invoked = Invoked([.. statements]);

        Assert.Equal(escapes, invoked.Contains(risky));
        Assert.Equal(escapes && again, invoked.Contains(safe));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void WritingATupleElementLeavesItsSiblingsUnknown(int? written, bool escapes)
    {
        var tuple = new TupleType([callback, callback]);
        var pair = new LocalVariable("pair", tuple);
        var stored = Call(new Method("Stored", tuple, [], Public), null, 0);
        var known = new TupleLiteralExpression(HandBuiltModel.Node(), [Callback(invokes: false), Callback(invokes: false)], [null, null], tuple);
        var flag = new LocalVariable("flag", new StructType("Boolean", "System", null, null, null));
        List<Statement> statements =
        [
            new LocalDeclarationStatement(pair, stored),
            new IfStatement(Ref(flag), HandBuiltModel.Block(Write(pair, known)), null),
        ];
        if(written is { } index)
        {
            statements.Add(new ExpressionStatement(
                new AssignmentExpression(HandBuiltModel.Node(), Element(pair, tuple, index), Callback(invokes: false), callback)));
        }

        statements.Add(new ExpressionStatement(
            new InvocationExpression(HandBuiltModel.Node(), Element(pair, tuple, 1), [risky], f.Int, method: null, parameterTypes: [callable])));

        Assert.Equal(escapes, Reach([.. statements]).Escaped.Any(use => ReferenceEquals(use.Group, risky)));
    }

    [Fact]
    public void AChainOfEscapedWritesSolvesEachClosureOncePerValueItCanReach()
    {
        const int length = 12;
        var chain = Enumerable.Range(0, length).Select(index => new LocalVariable($"v{index}", callable)).ToArray();
        List<Statement> statements = [.. chain.Select(variable => new LocalDeclarationStatement(variable, Lambda(Call(new Method(variable.Name, f.Int, [], Public), null, 0))))];
        statements.AddRange(chain.Select((variable, index) => Outside(Lambda(HandBuiltModel.Block(
            Write(variable, Ref(chain[(index + 1) % length])), new ReturnStatement(Invoke(variable), f.Int))))));
        var lookups = 0;

        var reached = Reach(() => lookups++, [.. statements]);

        Assert.Equal(1 + 2 * length, reached.Bodies.Count);
        Assert.InRange(lookups, 1, 4 * length * length);
    }

    [Fact]
    public void AVariableACallCannotNameStillHoldsWhatAnEarlierCallCaptured()
    {
        var input = new LocalVariable("input", callable);
        var given = new LocalVariable("given", callable);
        var last = new LocalVariable("last", callable);
        var keep = new LocalVariable("keep", callable);
        var make = new Method("Make", callable, [new Parameter(input.Name, callable)], Public)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(Lambda(Invoke(input)), callable)),
        };
        var remember = new Method("Remember", f.Int, [new Parameter(given.Name, callable)], Public)
        {
            Body = HandBuiltModel.Block(Write(last, Call(make, null, 0, Ref(given)))),
        };

        var invoked = Invoked(
            new LocalDeclarationStatement(last, safe),
            new LocalFunctionStatement(make, [input]),
            new LocalFunctionStatement(remember, [given]),
            new ExpressionStatement(Call(remember, null, 0, risky)),
            new LocalDeclarationStatement(keep, Ref(last)),
            Write(last, safe),
            new ExpressionStatement(Call(remember, null, 0, safe)),
            new ExpressionStatement(Invoke(keep)));

        Assert.Contains(risky, invoked);
    }

    private static MemberAccessExpression Element(LocalVariable pair, TupleType tuple, int index)
    {
        var field = tuple.PositionalFields[index];
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(pair), field.Name, field.Type, member: new FieldResult(field, tuple, []));
    }

    private static HashSet<FunctionReferenceExpression> Invoked(params Statement[] statements)
    {
        return [.. Reach(statements).Invoked.Select(use => use.Group)];
    }

    private static FunctionValueUses.Reachability Reach(params Statement[] statements)
    {
        return Reach(() => { }, statements);
    }

    private static FunctionValueUses.Reachability Reach(Action lookup, params Statement[] statements)
    {
        var root = new SourceRoot(HandBuiltModel.Block(statements), null, MistAssembly.Synthetic, null);
        return FunctionValueUses.FindReachability(new FlowGraphs(), [root], Array.Empty<SourceRoot>().ToLookup(caller => caller.Root),
            (_, method, closing) =>
            {
                lookup();
                return [new FunctionValueUses.Target(method, closing)];
            }, (_, _) => [], ImmutableHashSet<object>.Empty,
            includeEscapes: true);
    }

    private static FunctionReferenceExpression Group(string name, FunctionType type)
    {
        var method = new Method(name, type.ReturnType, [], Public) { Scope = new MethodScope(null) };
        return new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, type);
    }

    private LambdaExpression Callback(bool invokes)
    {
        var argument = new LocalVariable("argument", callable);
        Expression result = invokes ? Invoke(argument) : HandBuiltModel.Literal(f.Int, 0);
        return new LambdaExpression(HandBuiltModel.Node(), [argument], result, null, false, callback);
    }

    private LambdaExpression Lambda(Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, callable);
    }

    private LambdaExpression Lambda(Block body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, callable);
    }

    private ExpressionStatement Outside(Expression argument)
    {
        var method = new Method("Outside", f.Int, [new Parameter("argument", argument.Type)], Public);
        return new ExpressionStatement(Call(method, null, 0, argument));
    }

    private static ExpressionStatement Write(LocalVariable target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(target), value, target.Type));
    }

    private InvocationExpression Invoke(LocalVariable target, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), Ref(target), arguments, f.Int, method: null,
            parameterTypes: [.. arguments.Select(argument => argument.Type)]);
    }

    public enum CalleeWrite
    {
        LocalFunction,
        LocalFunctionThatRestores,
        EscapedLambda,
        AsyncBlock,
        BeforeTheEscape,
    }
}