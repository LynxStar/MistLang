using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A relevant local is released by its own scope whatever it is given to (drop-semantics 6.3), except to a Mist parameter,
/// whose body releases it; a task given to .NET is .NET's to complete.
/// </summary>
[Trait("Tier", "1")]
public sealed class RelevantPassReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a delegate", "relevant", true)]
    [InlineData("a .NET parameter", "relevant", true)]
    [InlineData("a .NET constructor", "relevant", true)]
    [InlineData("a Mist parameter", "relevant", false)]
    [InlineData("a .NET parameter", "a task", false)]
    public void ARelevantLocalGivenAwayIsStillReleasedByItsScope(string callee, string kind, bool released)
    {
        var type = kind == "relevant" ? f.Shared : f.Task;
        var local = f.Local("x", type);
        var declaration = Declare(local, f.Call(f.Making("Make", type)));

        var release = DropInsertion.ReleaseOf(declaration, [Run(Given(callee, type, Ref(local)))], LifetimePlan.Empty);

        Assert.Equal(released ? LifetimeRelease.AtExit : LifetimeRelease.None, release);
    }

    private Expression Given(string callee, IMistType type, Expression argument)
    {
        var dotnet = HandBuiltModel.Class("Console");
        dotnet.Modifiers = new MemberModifiers { IsClrProjected = true };
        switch(callee)
        {
            case "a delegate":
                return new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("d", new FunctionType([type], f.Void))), [argument], f.Void, null, [type]);
            case "a .NET constructor":
                var constructor = new Constructor("Console", dotnet, [new Parameter("value", type)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = dotnet };
                dotnet.ConstructorsList.Add(constructor);
                return new NewExpression(HandBuiltModel.Node(), dotnet, [argument], constructor, [], [type]);
            case "a .NET parameter":
                var show = new Method("Show", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = dotnet };
                dotnet.MethodsList.Add(show);
                return f.Call(show, argument);
            default:
                return f.Call(f.Taking("Keep", type), argument);
        }
    }
}