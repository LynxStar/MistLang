using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A narrowed optional of a struct is the receiver of its member in place, including across an await.
/// </summary>
[Trait("Tier", "2")]
public sealed class NarrowedValuePlaceTests
{
    private const string InPlace = "(global::MistNullable.Value(ref s))";

    private readonly HandBuiltModel built = new();
    private readonly StructType point = HandBuiltModel.Struct("Point");
    private readonly LocalVariable local;

    public NarrowedValuePlaceTests()
    {
        local = new LocalVariable("s", built.Interner.GetOrCreateUnionType([point, built.Type("Void")]));
    }

    [Fact]
    public void AMemberOfANarrowedStructOptionalIsReachedInPlace()
    {
        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Equal($"{InPlace}.Set(5);", Emit(Set(HandBuiltModel.Literal(built.Type("Int32"), 5))));
    }

    [Fact]
    public void AMemberOfANarrowedStructOptionalInAStatementThatAwaitsUsesAField()
    {
        var read = new Method("Read", built.Type("Int32"), [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], read.ReturnType, read, []);

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(Set(awaited));
        Assert.Contains("s.Checked().Item.Set(await Read());", emitted, StringComparison.Ordinal);
        Assert.Contains("Point copy = s.Value;", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Optional ??= ", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExpressionLambdaUsesItsOwnAwaitContext(bool isAsync)
    {
        var integer = built.Type("Int32");
        var taskInteger = TaskOf(integer);
        var read = new Method("Read", integer, [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], integer, read, []);
        var function = new FunctionType([], isAsync ? taskInteger : integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Set(awaited, integer).Expression, null, false, function)
        { IsAsync = isAsync };

        using var promotion = AsyncPromotion.Enter(built.Model);

        var expected = isAsync
            ? "async () => s.Checked().Item.Set(await Read());"
            : $"() => {InPlace}.Set(Read().GetAwaiter().GetResult());";
        Assert.Contains(expected, EmitWithOptional(new LocalDeclarationStatement(new LocalVariable("f", function), lambda)), StringComparison.Ordinal);
        Assert.Equal($"{InPlace}.Set(5);", Emit(Set(HandBuiltModel.Literal(integer, 5))));
    }

    [Fact]
    public void AnAsyncLiftUsesItsOperandAsTheAwaitContext()
    {
        var integer = built.Type("Int32");
        var read = new Method("Read", integer, [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], integer, read, []);
        var lift = new AsyncExpression(HandBuiltModel.Node(), Set(awaited, integer).Expression, TaskOf(integer), true);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Contains("System.Threading.Tasks.Task.Run(async () => s.Checked().Item.Set(await Read()));",
            EmitWithOptional(new ExpressionStatement(lift)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAwaitInTheOuterStatementDoesNotMakeASynchronousLambdaCopyItsReceiver()
    {
        var integer = built.Type("Int32");
        var function = new FunctionType([], integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Set(HandBuiltModel.Literal(integer, 5), integer).Expression,
            null, false, function);
        var read = new Method("Read", integer, [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], integer, read, []);
        var consume = new Method("Consume", built.Type("Void"), [new Parameter("f", function), new Parameter("n", integer)], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), consume),
            [lambda, awaited], consume.ReturnType, consume, []);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Equal($"Consume(() => {InPlace}.Set(5), await Read());", Emit(new ExpressionStatement(call)));
    }

    private IMistType TaskOf(IMistType result)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));
        return built.Interner.GetOrCreateConstructedType(task, [result]);
    }

    private ExpressionStatement Set(Expression argument, IMistType? result = null)
    {
        var set = new Method("Set", result ?? built.Type("Void"), [new Parameter("v", built.Type("Int32"))], new MemberModifiers());
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), local, point);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Set", set.ReturnType);
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), access, [argument], set.ReturnType, set, []));
    }

    private string EmitWithOptional(Statement statement)
    {
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, local.Type);
        var copy = new LocalReferenceExpression(HandBuiltModel.Node(), local, point);
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        var value = new DefaultExpression(HandBuiltModel.Node(), point);
        var block = HandBuiltModel.Block(
            new LocalDeclarationStatement(local, absent),
            new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, point, isCoalescing: true)),
            statement,
            new LocalDeclarationStatement(new LocalVariable("copy", point), copy));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitBlock(block, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static string Emit(Statement statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}