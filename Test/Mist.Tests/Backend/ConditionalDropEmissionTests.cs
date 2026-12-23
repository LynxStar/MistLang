using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConditionalDropEmissionTests
{
    private const string Present = @"if \(maybe is \{ \} (__e\d+)\)\n\s*\{\n\s*";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALambdaThatYieldsNothingAwaitsInsideAPresenceTest(bool yieldsVoid)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Dropped(yieldsVoid ? f.Void : f.Int32), null, false, new FunctionType([], f.Void));

        Assert.Matches($@"^\(\) =>\n\{{\n\s*{Present}\1\.GetAwaiter\(\)\.GetResult\(\);\n\s*\}}\n\}}$", Text(BodyEmitter.Render(lambda, new DiagnosticBag())));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AVoidResultBoundToALocalIsAwaitedBeforeTheDeclaration(bool called)
    {
        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(f.Local("result", f.Void), Dropped(f.Void, called))));

        Assert.Matches(@"is \{ \} (__e\d+)\)\n\{\n\s*await \1;\n\}\n\S*Void result = Standard\.Void\.Instance;$", emitted);
    }

    [Fact]
    public void ADiscardedResultThatOwesItsDropIsReleased()
    {
        var drop = Dropped(f.Shared);
        var body = HandBuiltModel.Block(LifetimeFragments.Run(drop));
        var emitted = LifetimeFragments.EmittedMethod(f.Function("Run", body));

        Assert.Matches(@"is \{ \} (__e\d+)\)\n\s*\{\n\s*\S+ (__e\d+) = await \1;\n\s*\2\??\.Drop\(\);", emitted);
    }

    private InvocationExpression Dropped(IMistType result, bool called = false)
    {
        var definition = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var drop = new Method("Drop", result, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        var optional = Optional(f.Model.Interner.GetOrCreateConstructedType(definition, [result]));
        Expression task = called
            ? new InvocationExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(f.Local("start", new FunctionType([], optional))), [], optional, null, [])
            : LifetimeFragments.Ref(f.Local("maybe", optional));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", result, isConditional: true);
        var dropped = new InvocationExpression(HandBuiltModel.Node(), access, [], OptionalUnion.IsVoid(result) ? result : Optional(result), drop, []);
        Assert.NotNull(TaskResult.Dropped(dropped));
        return dropped;
    }

    private IMistType Optional(IMistType type)
    {
        return f.Model.Interner.GetOrCreateUnionType([type, f.Void]);
    }

    private static string Text(string emitted)
    {
        return emitted.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }
}