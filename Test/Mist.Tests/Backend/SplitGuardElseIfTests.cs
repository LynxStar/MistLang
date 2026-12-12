using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SplitGuardElseIfTests
{
    [Fact]
    public void ElseIfRunsOnlyAfterTheSplitGuardFails()
    {
        var boolean = new StructType("Boolean", "Standard", null, null, null);
        var unit = new StructType("Void", "Standard", null, null, null);
        var condition = new BinaryExpression(Node(), Call("First", boolean), BinaryOperatorKind.LogicalAnd,
            Call("Second", boolean, Call("BeforeSecond", unit)), boolean);
        var alternative = new IfStatement(Call("Alternative", boolean, Call("BeforeAlternative", unit)),
            Block(new ExpressionStatement(Call("ElseIfBody", unit))),
            Block(new ExpressionStatement(Call("ElseBody", unit))));
        var body = Block(new IfStatement(condition, Block(new ExpressionStatement(Call("ThenBody", unit))), alternative));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var expected = """
            bool __e1 = false;
            if (First())
            {
                BeforeSecond();
                if (Second(global::Standard.Void.Instance))
                {
                    __e1 = true;
                    ThenBody();
                }
            }
            if (!__e1)
            {
                BeforeAlternative();
                if (Alternative(global::Standard.Void.Instance))
                {
                    ElseIfBody();
                }
                else
                {
                    ElseBody();
                }
            }
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    private static InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var method = new Method(name, result, [.. arguments.Select((argument, index) => new Parameter("p" + index, argument.Type))],
            new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method,
            [.. arguments.Select(argument => argument.Type)]);
    }
}