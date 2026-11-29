using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A fresh value a statement holds only to read runs its drop where that statement ends, so a pure member sees that drop
/// once, whichever list found the value; a value an owner takes is that owner's to drop, and a relevant local given to a
/// .NET parameter is still dropped by its scope.
/// </summary>
[Trait("Tier", "2")]
public sealed class LentValueExitDropTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("relevant", "read through a field", 1)]
    [InlineData("relevant", "given to a .NET parameter", 1)]
    [InlineData("relevant", "given to a Mist parameter", 0)]
    [InlineData("relevant", "declared", 0)]
    [InlineData("linear", "read through a field", 1)]
    [InlineData("linear", "given to a .NET parameter", 0)]
    public void AFreshValueHeldOnlyToReadDropsOnceWhereItsStatementEnds(string discipline, string use, int drops)
    {
        var type = discipline == "linear" ? f.Token : f.Shared;
        var fresh = f.New(1, type);
        Statement statement = use switch
        {
            "read through a field" => Run(Read(fresh, type)),
            "given to a .NET parameter" => Run(f.Call(Foreign(type), fresh)),
            "given to a Mist parameter" => Run(f.Call(f.Taking("Keep", type), fresh)),
            _ => Declare(f.Local("x", type), fresh),
        };

        var exits = PurityJudge.ExitDrops(HandBuiltModel.Block(statement), member: null).Where(exit => ReferenceEquals(exit.At, fresh.Node) && exit.Name != "x");

        Assert.Equal(drops, exits.Count());
    }

    [Fact]
    public void ARelevantLocalGivenToADotNetParameterIsStillDroppedByItsScope()
    {
        var x = f.Local("x", f.Shared);

        var exits = PurityJudge.ExitDrops(HandBuiltModel.Block(Declare(x, f.New(1, f.Shared)), Run(f.Call(Foreign(f.Shared), Ref(x)))), member: null);

        _ = Assert.Single(exits, exit => exit.Name == "x");
    }

    private Method Foreign(IMistType type)
    {
        var dotnet = HandBuiltModel.Class("Console");
        dotnet.Modifiers = new MemberModifiers { IsClrProjected = true };
        var show = new Method("Show", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = dotnet };
        dotnet.MethodsList.Add(show);
        return show;
    }

    private MemberAccessExpression Read(Expression receiver, ClassType type)
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = type };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Id", f.Int32, member: new FieldResult(id, type, []));
    }
}