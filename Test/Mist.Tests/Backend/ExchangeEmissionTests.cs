using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ExchangeEmissionTests
{
    private readonly HandBuiltModel model = new();

    private IMistType Int => model.Type("Int32");

    [Fact]
    [Trait("Tier", "2")]
    public void ASwapPassesBothOperandsByReference()
    {
        var swap = new SwapExpression(HandBuiltModel.Node(), Local("a"), Local("b"), model.Type("Void"));

        Assert.Equal("MistExchange.Swap(ref a, ref b)", Emit(swap));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplaceTakesItsSlotByReferenceAheadOfItsValue()
    {
        var items = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("items", model.Type("Array")));
        var slot = new IndexExpression(HandBuiltModel.Node(), items, Call("Next"), Int);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), slot, HandBuiltModel.Literal(Int, 9), Int);

        Assert.Equal("MistExchange.Replace(ref items[Next()], 9)", Emit(replace));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATakeAssignsWhatTheReplaceOfItsSourceYields()
    {
        var taken = new ReplaceExpression(HandBuiltModel.Node(), Local("b"), new DefaultExpression(HandBuiltModel.Node(), Int), Int, isTake: true);
        var take = new AssignmentExpression(HandBuiltModel.Node(), Local("a"), taken, Int);

        Assert.StartsWith("a = MistExchange.Replace(ref b, ", Emit(take), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheHelpersReadEachOldValueBeforeTheyStore()
    {
        var writer = new CSharpWriter();
        ExchangeLowering.Emit(writer);
        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();

        Assert.True(lines.IndexOf("var held = left;") < lines.IndexOf("left = right;"));
        Assert.True(lines.IndexOf("left = right;") < lines.IndexOf("right = held;"));
        Assert.True(lines.IndexOf("var old = slot;") < lines.IndexOf("slot = value;"));
        Assert.True(lines.IndexOf("slot = value;") < lines.IndexOf("return old;"));
        Assert.DoesNotContain(-1, new[] { "var held = left;", "right = held;", "var old = slot;", "return old;" }.Select(line => lines.IndexOf(line)));
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, Int));
    }

    private InvocationExpression Call(string name)
    {
        var method = new Method(name, Int, [], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], Int, method, []);
    }

    private static string Emit(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}