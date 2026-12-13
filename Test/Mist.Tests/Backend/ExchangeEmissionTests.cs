using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ExchangeEmissionTests
{
    private readonly HandBuiltModel model = new();

    public ExchangeEmissionTests()
    {
        model.Type("Int32").Modifiers = new MemberModifiers { IsIntrinsic = true };
    }

    private IMistType Int => model.Type("Int32");

    [Fact]
    [Trait("Tier", "2")]
    public void ASwapPassesBothOperandsByReference()
    {
        var swap = new SwapExpression(HandBuiltModel.Node(), Local("a"), Local("b"), model.Type("Void"));

        Assert.Equal("global::MistExchange.Swap(ref a, ref b)", Emit(swap));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplacePassesItsValueAheadOfItsSlotByReference()
    {
        var items = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("items", model.Type("Array")));
        var slot = new IndexExpression(HandBuiltModel.Node(), items, Call("Next"), Int);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), slot, HandBuiltModel.Literal(Int, 9), Int);

        Assert.Equal("global::MistExchange.Replace<int>(9, ref items[Next()])", Emit(replace));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplaceNamesItsSlotsTypeSoANarrowSlotTakesAnIntConstant()
    {
        var small = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("small", model.Type("Byte")));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), small, HandBuiltModel.Literal(Int, 7), small.Type);

        Assert.Equal("global::MistExchange.Replace<byte>(7, ref small)", Emit(replace));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATakeFromAnOptionalLeavesAbsenceBehind()
    {
        var optional = model.Interner.GetOrCreateUnionType([Int, model.Type("Void")]);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("b", optional));
        var taken = new ReplaceExpression(HandBuiltModel.Node(), source, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional), optional, isTake: true);

        Assert.Equal("global::MistExchange.Replace<int?>(null, ref b)", Emit(taken));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATakeAssignsWhatTheReplaceOfItsSourceYields()
    {
        var taken = new ReplaceExpression(HandBuiltModel.Node(), Local("b"), new DefaultExpression(HandBuiltModel.Node(), Int), Int, isTake: true);
        var take = new AssignmentExpression(HandBuiltModel.Node(), Local("a"), taken, Int);

        Assert.Equal("a = global::MistExchange.Replace<int>(default(int), ref b)", Emit(take));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheHelpersAreWrittenOnlyWhenAnOperatorWasLowered()
    {
        ExchangeLowering.Reset();
        Assert.False(ExchangeLowering.Used());

        _ = ExchangeLowering.Swap("a", "b");
        Assert.True(ExchangeLowering.Used());

        ExchangeLowering.Reset();
        _ = ExchangeLowering.Replace("a", "1", "int");
        Assert.True(ExchangeLowering.Used());
        ExchangeLowering.Reset();
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ExchangesCanUseTheCapturedReceiverWritePath()
    {
        ExchangeLowering.Reset();

        Assert.Equal("Storage.Replace(Value(), ref Slot())", ExchangeLowering.Replace("Slot()", "Value()", "S", "Storage"));
        Assert.Equal("Storage.Swap(ref Left(), ref Right())", ExchangeLowering.Swap("Left()", "Right()", "Storage"));
        Assert.False(ExchangeLowering.Used());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplaceWhoseResultIsUnusedIsAStatementAsItIsWithoutADiscard()
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitStatement(new ExpressionStatement(new ReplaceExpression(HandBuiltModel.Node(), Local("a"), HandBuiltModel.Literal(Int, 1), Int)), writer, new DiagnosticBag());

        Assert.Equal("global::MistExchange.Replace<int>(1, ref a);", writer.ToString().Trim());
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