using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class HeldFunctionWorkTests
{
    private const int Functions = 12;

    private readonly HandlingFragments f = new();

    [Theory]
    [InlineData("each calls the next twice")]
    [InlineData("each calls every other")]
    [InlineData("each calls every other in a block")]
    public void WorkGrowsWithTheCallsWrittenAndNotWithThePathsThroughThem(string shape)
    {
        var (calls, asked) = Asked(shape, Functions);

        Assert.InRange(asked, calls, 10 * Functions * calls);
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(80, false)]
    [InlineData(80, true)]
    public void WorkGrowsWithTheFunctionsHandedOverAndNotWithTheOnesHandedOverBefore(int count, bool capturesItsOwnValue)
    {
        var place = OwnedSlotFragments.Hold(f.Host, "Place", f.Box);
        var refresh = f.Define(f.Host, "Refresh", f.Void, isStatic: false, [], _ => []);
        var runs = new FunctionType([], f.Void);
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var given = new LocalVariable("given", f.Box) { Parameter = new Parameter("given", f.Box, default) };
        var handed = Enumerable.Range(0, count).Select(index => Named($"own{index}", f.Box)).SelectMany(own => new[]
        {
            Let(own, Use(given)),
            Do(Calling(take, new LambdaExpression(Node(), [], null, Block(
                Set(Static(place), capturesItsOwnValue ? Use(own) : New(f.Box)), Do(On(new ThisExpression(Node(), f.Host), refresh))), isStatic: false, runs))),
        });
        var asked = 0;
        var member = new Method("Read", f.Void, [given.Parameter!], default) { DeclaringType = f.Host, Body = Block([.. handed]) };

        _ = new HeldValues(new FlowGraphs(), [member.Body], member, f.Host, new Changeability(new OwnedSlotFragments().Clones()), signatureOf, _ => null);

        Assert.InRange(asked, count, 40 * count);

        HandlingSignature? signatureOf(CalledMember called)
        {
            asked += ReferenceEquals(called.Member, refresh) ? 1 : 0;
            return HandlingSignature.Nothing;
        }
    }

    [Fact]
    public void WorkDoesNotGrowWithTheSetsOfFunctionsThatFunctionsHandToOneAnother()
    {
        var place = OwnedSlotFragments.Hold(f.Host, "Place", f.Box);
        var runs = new FunctionType([], f.Void);
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var given = Enumerable.Range(0, Functions).Select(index => new Parameter($"run{index}", runs, default)).ToList();
        var functions = given.ConvertAll(parameter => new Method($"F{parameter.Name}", f.Void, [parameter], default) { Body = Block() });

        for(var i = 0; i < Functions; i++)
        {
            var own = new LocalVariable(given[i].Name, runs) { Parameter = given[i] };
            var next = functions[(i + 1) % Functions];
            functions[i].Body!.Statements = Block(Do(Calling(take, Use(own))), new IfStatement(f.Number(1), Block(Do(Calling(next, changing(run(own)))), Do(Calling(next, Use(own)))), null)).Statements;
        }

        var asked = 0;
        var member = new Method("Read", f.Void, [], default)
        {
            DeclaringType = f.Host,
            Body = Block([.. functions.Select(function => new LocalFunctionStatement(function, [])), Do(Calling(functions[0], changing()))]),
        };

        _ = new HeldValues(new FlowGraphs(), [member.Body], member, f.Host, new Changeability(new OwnedSlotFragments().Clones()), signatureOf, _ => null);

        Assert.InRange(asked, Functions, 20_000);

        Expression changing(params Statement[] also)
        {
            return new LambdaExpression(Node(), [], null, Block([Set(Static(place), New(f.Box)), .. also]), isStatic: false, runs);
        }

        Statement run(LocalVariable function)
        {
            return Do(new InvocationExpression(Node(), Use(function), [], f.Void, null, []));
        }

        HandlingSignature? signatureOf(CalledMember called)
        {
            asked += called.LocalFunction is null ? 0 : 1;
            Assert.True(asked < 100_000, "The functions are followed for every set of functions they are handed.");
            return HandlingSignature.Nothing;
        }
    }

    [Theory]
    [InlineData("leave one in a local", 48)]
    [InlineData("run a local, then leave one in it", 48)]
    [InlineData("each leave one in a local of its own", 16)]
    [InlineData("each leave one in a local of its own", 48)]
    [InlineData("run a field, then leave one in it", 48)]
    public void WorkDoesNotGrowWithTheSetsOfFunctionsThatFunctionsLeaveOneAnother(string shape, int count)
    {
        var runs = new FunctionType([], f.Void);
        var kept = OwnedSlotFragments.Hold(f.Host, "Kept", runs);
        var own = Enumerable.Range(0, count).Select(index => Named($"go{index}", runs)).ToList();
        var functions = own.ConvertAll(local => new Method($"F{local.Name}", f.Void, [], default) { Body = Block() });
        var asked = 0;

        for(var i = 0; i < count; i++)
        {
            var leaves = Set(placeOf(i), new LambdaExpression(Node(), [], null, Block(), isStatic: false, runs));
            functions[i].Body!.Statements =
            [
                new IfStatement(f.Number(1), Block(Do(Calling(functions[(i + 1) % count])), Do(Calling(functions[(i + 7) % count]))), null),
                .. shape.StartsWith("run", StringComparison.Ordinal) ? [Do(new InvocationExpression(Node(), placeOf(i), [], f.Void, null, [])), leaves] : new[] { leaves },
            ];
        }

        var member = new Method("Read", f.Void, [], default)
        {
            DeclaringType = f.Host,
            Body = Block([.. own.Select(local => Let(local, new LambdaExpression(Node(), [], null, Block(), isStatic: false, runs))), .. functions.Select(function => new LocalFunctionStatement(function, [])), Do(Calling(functions[0]))]),
        };

        _ = new HeldValues(new FlowGraphs(), [member.Body], member, f.Host, new Changeability(new OwnedSlotFragments().Clones()), signatureOf, _ => null);

        Assert.InRange(asked, count, 400 * count);

        Expression placeOf(int index)
        {
            return shape.Contains("field", StringComparison.Ordinal) ? Static(kept) : Use(own[shape.StartsWith("each", StringComparison.Ordinal) ? index : 0]);
        }

        HandlingSignature? signatureOf(CalledMember called)
        {
            asked += called.LocalFunction is null ? 0 : 1;
            return HandlingSignature.Nothing;
        }
    }

    private (int Calls, int Asked) Asked(string shape, int count)
    {
        var functions = Enumerable.Range(0, count).Select(index => new Method($"F{index}", f.Void, [], default) { Body = Block() }).ToList();
        var calls = 1;

        for(var i = 0; i < count; i++)
        {
            var called = shape == "each calls the next twice" ? functions.Skip(i + 1).Take(1).SelectMany(next => new[] { next, next }) : functions.Where((_, index) => index != i);
            var body = called.SelectMany((next, index) => new[] { Call(next, shape), Let(Named($"after{index}", f.Box), New(f.Box)) }).ToArray();
            calls += body.Length / 2;
            functions[i].Body!.Statements = Block(new IfStatement(f.Number(1), Block(body), null)).Statements;
        }

        var asked = 0;
        var member = new Method("Read", f.Void, [], default)
        {
            DeclaringType = f.Host,
            Body = Block([.. functions.Select(function => new LocalFunctionStatement(function, [])), Do(Calling(functions[0]))]),
        };

        _ = new HeldValues(new FlowGraphs(), [member.Body], member, f.Host, new Changeability(new OwnedSlotFragments().Clones()), signatureOf, _ => null);

        return (calls, asked);

        HandlingSignature? signatureOf(CalledMember called)
        {
            asked += called.LocalFunction is null ? 0 : 1;
            Assert.True(asked < 200_000, "The functions are followed along every path.");
            return HandlingSignature.Nothing;
        }
    }

    private Statement Call(Method function, string shape)
    {
        var call = Do(Calling(function));

        return shape == "each calls every other in a block" ? new WithBlockStatement(New(f.Box), Block(call)) : call;
    }
}