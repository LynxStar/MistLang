using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    public void AControlStatementReachUsesTheSameAwaitBoundaryAsStoragePlanning(bool forLoop)
    {
        var boolean = built.Type("Boolean");
        var awaited = AwaitedRead(boolean);
        var set = Set(HandBuiltModel.Literal(built.Type("Int32"), 7), boolean);
        Statement statement = forLoop
            ? new ForStatement(null, awaited, set.Expression, HandBuiltModel.Block())
            : new IfStatement(set.Expression, HandBuiltModel.Block(new ExpressionStatement(awaited)), null);

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(statement);
        Assert.Contains("s.Checked().Item.Set(7)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("s.Value.Set(7)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WholeOptionalLoansUseTheNativeSlotBetweenAwaitingWrites(bool nested)
    {
        var awaited = AwaitedRead(built.Type("Int32"));
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var keep = new Method("Keep", built.Type("Void"), [parameter], new MemberModifiers());

        ExpressionStatement loan()
        {
            return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(),
                new MethodReferenceExpression(HandBuiltModel.Node(), keep), [new LocalReferenceExpression(HandBuiltModel.Node(), local)], keep.ReturnType, keep, []));
        }

        using var promotion = AsyncPromotion.Enter(built.Model);

        Statement[] writes = [loan(), Set(awaited), loan(), Set(awaited)];
        var condition = HandBuiltModel.Literal(built.Type("Boolean"), true);
        var emitted = EmitWithOptional(nested ? [new IfStatement(condition, HandBuiltModel.Block(writes), null)] : writes);
        var lines = emitted.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var firstLoan = Array.IndexOf(lines, "Keep(ref s.Borrow().Native);");
        Assert.True(firstLoan >= 0, emitted);
        Assert.Equal(new[]
        {
            "Keep(ref s.Borrow().Native);",
            "s.Checked().Item.Set(await Read());",
            "Keep(ref s.Borrow().Native);",
            "s.Checked().Item.Set(await Read());",
        }, lines.Skip(firstLoan).Take(4));
    }

    [Fact]
    public void ACallbackCreatedDuringALoanUsesTheCurrentPayloadLocation()
    {
        var integer = built.Type("Int32");
        var function = new FunctionType([], integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Set(HandBuiltModel.Literal(integer, 5), integer).Expression,
            null, false, function);
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var keep = new Method("Keep", built.Type("Void"), [parameter, new Parameter("callback", function)], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep),
            [new LocalReferenceExpression(HandBuiltModel.Node(), local), lambda], keep.ReturnType, keep, []);
        var write = Set(AwaitedRead(integer));

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(new ExpressionStatement(call), write);
        Assert.Contains("Keep(ref s.Borrow().Native, () => s.Place().Set(5));", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Checked().Item.Set(await Read());", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Keep(ref s.Native) + await Read()")]
    [InlineData(false, "await Read() + Keep(ref s.Native)")]
    public void AWholeOptionalLoanAndAwaitingReceiverShareStorage(bool loanFirst, string orderedArguments)
    {
        var integer = built.Type("Int32");
        var loan = Keep(integer);
        var awaited = AwaitedRead(integer);
        var argument = new BinaryExpression(HandBuiltModel.Node(), loanFirst ? loan : awaited, BinaryOperatorKind.Add,
            loanFirst ? awaited : loan, integer);

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(Set(argument));
        Assert.Contains("new global::MistSharedNullableStorage<Point>(", emitted, StringComparison.Ordinal);
        Assert.Contains($"s.Checked().Slot.Item.Set({orderedArguments});", emitted, StringComparison.Ordinal);
        Assert.Contains("Point copy = s.Value;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ALocalFunctionCanBorrowTheSameOptionalThatTheCallerWritesAcrossAwait()
    {
        var integer = built.Type("Int32");
        var function = new Method("KeepLocal", integer, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(Keep(integer), integer)),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function),
            [], integer, function, []);
        var write = Set(AwaitedRead(integer));

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(new LocalFunctionStatement(function, []), new ExpressionStatement(call), write);
        Assert.Contains("return Keep(ref s.Native);", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Checked().Slot.Item.Set(await Read());", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AWholeOptionalAddressCanBeTakenAfterTheRemainingArgumentsAwait()
    {
        var integer = built.Type("Int32");
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var keep = new Method("Keep", integer, [parameter, new Parameter("next", integer)], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep),
            [new LocalReferenceExpression(HandBuiltModel.Node(), local), AwaitedRead(integer)], integer, keep, []);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Contains("s.Checked().Slot.Item.Set(Keep(next: await Read(), value: ref s.Native));",
            EmitWithOptional(Set(call)), StringComparison.Ordinal);
    }

    [Fact]
    public void ACollectionOfAwaitedArgumentsIsEmittedInOrderBeforeTheDeferredLoan()
    {
        var integer = built.Type("Int32");
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var rest = new Parameter("rest", SizedSequenceTypes.ArrayOf(integer, null)) { IsFlattened = true };
        var keep = new Method("Keep", integer, [parameter, rest], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep),
            [new LocalReferenceExpression(HandBuiltModel.Node(), local), AwaitedRead(integer), HandBuiltModel.Literal(integer, 5)],
            integer, keep, []);

        using var promotion = AsyncPromotion.Enter(built.Model);

        Assert.Contains("s.Checked().Slot.Item.Set(Keep(rest: (int[])[await Read(), 5], value: ref s.Native));",
            EmitWithOptional(Set(call)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "Keep(ref s.Borrow().Native)", "s.Checked().Item.Set")]
    [InlineData(true, "ref Keep(ref s.Native)", "s.Checked().Slot.Item.Set")]
    public void ARefReturnCanBeCopiedOrUsedAsAnAliasBeforeAnAwait(bool isAlias, string initializer, string receiver)
    {
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var keep = new Method("Keep", local.Type, [parameter], new MemberModifiers { IsRef = true });
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep),
            [new LocalReferenceExpression(HandBuiltModel.Node(), local)], local.Type, keep, []);
        var binding = new LocalDeclarationStatement(new LocalVariable("saved", local.Type) { IsRef = isAlias }, call);
        var write = Set(AwaitedRead(built.Type("Int32")));

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(binding, write);
        Assert.Contains($"saved = {initializer};", emitted, StringComparison.Ordinal);
        Assert.Contains($"{receiver}(await Read());", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefBindingOfTheWholeOptionalUsesItsNativeSlot()
    {
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), local, point);
        var declaration = new LocalDeclarationStatement(new LocalVariable("alias", local.Type) { IsRef = true }, narrowed);
        var write = Set(AwaitedRead(built.Type("Int32")));

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithOptional(declaration, write);
        Assert.Contains("alias = ref s.Native;", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Checked().Slot.Item.Set(await Read());", emitted, StringComparison.Ordinal);
    }

    private InvocationExpression Keep(IMistType result)
    {
        var parameter = new Parameter("value", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var keep = new Method("Keep", result, [parameter], new MemberModifiers());
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep),
            [new LocalReferenceExpression(HandBuiltModel.Node(), local)], result, keep, []);
    }

    [Fact]
    public void ADeconstructedOptionalGetsSuspensionStorage()
    {
        var integer = built.Type("Int32");
        var marker = new LocalVariable("marker", integer);
        var pairType = built.Interner.GetOrCreateTupleType([local.Type, integer]);
        var pair = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("pair", pairType));
        var declaration = new TupleDeconstructionStatement([local, marker], pair);
        var write = Set(AwaitedRead(integer));

        using var promotion = AsyncPromotion.Enter(built.Model);

        var emitted = EmitWithDeclaration(declaration, write);
        Assert.Contains("s = new global::MistNullableStorage<Point>(", emitted, StringComparison.Ordinal);
        Assert.Contains("s.Checked().Item.Set(await Read());", emitted, StringComparison.Ordinal);
        Assert.Contains("Point copy = s.Value;", emitted, StringComparison.Ordinal);
    }

    private InvocationExpression AwaitedRead(IMistType result)
    {
        var read = new Method("Read", result, [], new MemberModifiers());
        built.Model.TaskDrops.RecordDrop(read);
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [], result, read, []);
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

    private string EmitWithOptional(params Statement[] statements)
    {
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, local.Type);
        return EmitWithDeclaration(new LocalDeclarationStatement(local, absent), statements);
    }

    private string EmitWithDeclaration(Statement declaration, params Statement[] statements)
    {
        var copy = new LocalReferenceExpression(HandBuiltModel.Node(), local, point);
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        var value = new DefaultExpression(HandBuiltModel.Node(), point);
        var block = HandBuiltModel.Block([
            declaration,
            new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, point, isCoalescing: true)),
            .. statements,
            new LocalDeclarationStatement(new LocalVariable("copy", point), copy)]);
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