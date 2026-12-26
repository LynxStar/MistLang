using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed partial class LocalLifetimeEmissionTests
{
    [Fact]
    public void ReleasedBindingsFollowNestedStatementsWithinTheCurrentCallable()
    {
        var task = Task("Task<>", SubstructuralDiscipline.Relevant);
        var inElseIf = Declare(f.Local("branchTask", task), f.Call(Producer(task)));
        var atLoopExit = Declare(f.Local("loopTask", task), f.Call(Producer(task)));
        var inLoopBody = Declare(f.Local("bodyTask", task), f.Call(Producer(task)));
        var inFunction = Declare(f.Local("functionTask", task), f.Call(Producer(task)));

        var branch = new IfStatement(f.Condition(), HandBuiltModel.Block(), f.If(HandBuiltModel.Block(inElseIf)));
        var loop = new ForStatement(atLoopExit, f.Condition(), null, HandBuiltModel.Block(inLoopBody));
        var nested = new Method("Nested", f.Int32, [], default) { Body = HandBuiltModel.Block(inFunction) };
        var body = HandBuiltModel.Block(branch, loop, new LocalFunctionStatement(nested, []));

        Assert.Equal([inElseIf, atLoopExit, inLoopBody], DropInsertion.ReleasedBindings(body));
    }
}