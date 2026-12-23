using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CalledMemberTests
{
    private readonly StructType number = new("Int32", "System", new Scope(null), null, null);

    [Theory]
    [InlineData("System.Collections.Generic", "List", true, true)]
    [InlineData("Standard", "List", true, true)]
    [InlineData("System", "Array", true, true)]
    [InlineData("System.Linq", "Enumerable", true, true)]
    [InlineData("System.Collections.Generic", "List", false, false)]
    [InlineData("System.Threading.Tasks", "Task", true, false)]
    public void OnlyListedForeignMembersRunAFunctionAtOnce(string within, string name, bool isForeign, bool expected)
    {
        Assert.Equal(expected, IsRunAtOnce(within, name, isForeign, number, new FunctionType([], number)));
    }

    [Fact]
    public void ListMemberThatTakesAnElementOnlyKeepsAFunction()
    {
        Assert.False(IsRunAtOnce("System.Collections.Generic", "List", isForeign: true, number, new TypeParameter("T", 0, new Scope(null), null)));
    }

    [Fact]
    public void SequenceThatRunsAFunctionWhileItIsReadDoesNotRunItAtOnce()
    {
        var sequence = new AbstractType("IEnumerable", "System.Collections.Generic", new Scope(null), null, null);

        Assert.False(IsRunAtOnce("System.Linq", "Enumerable", isForeign: true, sequence, new FunctionType([], number)));
    }

    private static bool IsRunAtOnce(string within, string name, bool isForeign, IMistType returns, IMistType takes)
    {
        var given = new Parameter("run", takes, default);
        var called = new CalledMember(new Method("Run", returns, [given], default), "Run", TypeSubstitution.Empty, [])
        {
            DeclaringType = new ClassType(name, within, new Scope(null), null, null),
            IsForeign = isForeign,
        };

        return called.RunsAtOnce(new HandedArgument(HandBuiltModel.Literal(takes, 1), given, "run", IsByWritableReference: false));
    }
}