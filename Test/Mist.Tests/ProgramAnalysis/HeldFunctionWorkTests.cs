using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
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

        _ = new HeldValues([member.Body], member, f.Host, new Changeability(new OwnedSlotFragments().Clones()), signatureOf, _ => null);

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