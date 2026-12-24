using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

/// <summary>
/// C# makes an expression tree of a lambda passed to an <c>IQueryable</c>, and a tree admits no attribute, statement body
/// or collection expression, so a query names the hidden values its lambdas pass outside itself.
/// </summary>
[Trait("Tier", "2")]
public sealed class QueriedValuesTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    private readonly HandBuiltSlots slots = new();

    private readonly ConcreteType split;

    private readonly TypeParameter s;

    private readonly TypeParameter built;

    private readonly TypeParameter caller;

    public QueriedValuesTests()
    {
        split = shapes.Type("Split");
        s = Parameter(split, "S");
        built = Parameter(shapes.Type("Maker", isStruct: true));
        built.ConstraintsList.Add(new ConstructorConstraint([]));
        caller = Parameter(shapes.Type("Caller"), "C");
        _ = Close(shapes.String);
        _ = Close(Optional(shapes.String));
    }

    [Fact]
    public void AFactoryAQueryPasses_IsNamedOutsideTheQuery()
    {
        Assert.Equal("((System.Func<Probe.Split<C>>)([MistPlaced] () => new Probe.Split<C>(__closing_C)) switch { var __e1ǀqueried => "
            + "source.Select((int x) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })", Emit(Query("System.Linq.IQueryable", Create(Close(caller)))));
    }

    [Fact]
    public void AWitnessAQueryPasses_IsNamedOutsideTheQuery()
    {
        var created = Create(Construct(split, new TupleType([shapes.Integer, caller])));

        var emitted = Emit(Query("System.Linq.IQueryable", created));

        Assert.EndsWith("switch { var __e1ǀqueried => source.Select((int x) => new Probe.Split<(int, C)>(__e1ǀqueried)) })", emitted, StringComparison.Ordinal);
        Assert.Contains(".At([..(MistAbsence.Within(\"1.\", __closing_C.Lengths))])) switch {", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryCalledOnAnOptionalSource_NamesItsFactoryOutsideToo()
    {
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", Optional(Sequence("System.Linq.IQueryable"))));
        var query = Select(source, Lambda("x", Create(Close(caller)), null, Close(caller)), isConditional: true);

        Assert.Equal("((System.Func<Probe.Split<C>>)([MistPlaced] () => new Probe.Split<C>(__closing_C)) switch { var __e1ǀqueried => "
            + "source?.Select((int x) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })", Emit(query));
    }

    [Fact]
    public void ASequenceBoundByAPattern_MayBeAQueryInCSharp()
    {
        var bound = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", Sequence("System.Collections.Generic.IEnumerable")) { IsPatternBound = true });

        Assert.EndsWith("switch { var __e1ǀqueried => source.Select((int x) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })",
            Emit(Select(bound, Lambda("x", Create(Close(caller)), null, Close(caller)))), StringComparison.Ordinal);
    }

    [Fact]
    public void ASequenceReadFromAnAnonymousValue_MayBeAQueryInCSharp()
    {
        var sequence = Sequence("System.Collections.Generic.IEnumerable");
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", new AnonymousType(["Source"], [sequence])));
        var member = new MemberAccessExpression(HandBuiltModel.Node(), held, "Source", sequence);

        Assert.EndsWith("switch { var __e1ǀqueried => held.Source.Select((int x) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })",
            Emit(Select(member, Lambda("x", Create(Close(caller)), null, Close(caller)))), StringComparison.Ordinal);
    }

    [Fact]
    public void ALambdaPassedToAnySequenceThatIsNoQuery_KeepsItsFactory()
    {
        Assert.Equal("source.Select((int x) => new Probe.Maker<Probe.Split<C>>([MistPlaced] () => new Probe.Split<C>(__closing_C)))",
            Emit(Query("System.Collections.Generic.IEnumerable", Create(Close(caller)))));
    }

    [Theory]
    [InlineData("n")]
    [InlineData("x")]
    public void AWitnessThatReadsACapturedValue_IsMadeByADelegateTheLambdaPassesTheValueTo(string name)
    {
        var capture = new SlotCapture(name, shapes.Integer, shapes.Integer, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, shapes.Integer)), 0);

        var emitted = Emit(Query("System.Linq.IQueryable", Create(Construct(split, slots.ArrayOf(capture.Value)))));

        Assert.Equal("((System.Func<int, MistClosing<int[]>>)((int __c0ǀqueried) => MistClosing<int[]>.Plain.At([(int)(__c0ǀqueried)])) switch { var __e1ǀqueried => "
            + $"source.Select((int x) => new Probe.Split<int[]>(__e1ǀqueried({name}))) }})", emitted);
    }

    [Fact]
    public void AQueryWhoseLambdaParameterIsNamedLikeTheNamespace_StillNamesTheFactory()
    {
        Assert.Equal("((System.Func<Probe.Split<C>>)([MistPlaced] () => new Probe.Split<C>(__closing_C)) switch { var __e1ǀqueried => "
            + "source.Select((int Probe) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })", Emit(Query("System.Linq.IQueryable", Create(Close(caller)), "Probe")));
    }

    [Fact]
    public void AQueryAfterAStatementLambda_NamesItsOwnFactoryAndLeavesTheStatementsTheirs()
    {
        var statements = HandBuiltModel.Block(new ReturnStatement(Create(Close(caller)), Close(caller)));
        var enumerated = Select(Source("System.Collections.Generic.IEnumerable"), Lambda("y", null, statements, Close(caller)), Sequence("System.Linq.IQueryable"));

        var emitted = Emit(Select(enumerated, Lambda("x", Create(Close(caller)), null, Close(caller))));

        Assert.StartsWith("((System.Func<Probe.Split<C>>)([MistPlaced] () => new Probe.Split<C>(__closing_C)) switch { var __e1ǀqueried => source.Select((int y) =>", emitted, StringComparison.Ordinal);
        Assert.Contains("return new Probe.Maker<Probe.Split<C>>([MistPlaced] () => new Probe.Split<C>(__closing_C));", emitted, StringComparison.Ordinal);
        Assert.EndsWith(".Select((int x) => new Probe.Maker<Probe.Split<C>>(__e1ǀqueried)) })", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryNothingReads_IsAssignedToTheDiscard()
    {
        var query = Query("System.Linq.IQueryable", Create(Close(caller)));

        var emitted = Emit(writer => BodyEmitter.EmitStatement(new ExpressionStatement(query), writer, new DiagnosticBag()));

        Assert.StartsWith("_ = ((System.Func<Probe.Split<C>>)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryAVoidLambdaRuns_IsAssignedToTheDiscard()
    {
        var action = new FunctionType([], new StructType("Void", "Standard", new Scope(null), null, null));
        var run = new LambdaExpression(HandBuiltModel.Node(), [], Query("System.Linq.IQueryable", Create(Close(caller))), null, isStatic: false, action);

        Assert.Contains("_ = ((System.Func<Probe.Split<C>>)", Emit(run), StringComparison.Ordinal);
    }

    [Fact]
    public void ATypeTestThatComparesWitnessesInAQuery_IsMadeByADelegateTheLambdaPassesTheValueTo()
    {
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), Construct(split, caller), binding: null);

        Assert.Equal("((System.Func<object, bool>)((object __c0ǀqueried) => (__c0ǀqueried is Probe.Split<C> __e1 && __e1.__closing_S.Same(__closing_C.Values))) "
            + "switch { var __e2ǀqueried => source.Select((int x) => __e2ǀqueried(held)) })", Emit(Query("System.Linq.IQueryable", Test(pattern))));
    }

    [Fact]
    public void AFactoryPassedByTheValueATypeTestReads_IsNamedOutsideTheQueryToo()
    {
        var emitted = Emit(Query("System.Linq.IQueryable", Test(new TypeTestPattern(HandBuiltModel.Node(), Construct(split, caller), binding: null), Create(Close(caller)))));

        Assert.StartsWith("((System.Func<Probe.Split<C>>)([MistPlaced] () => new Probe.Split<C>(__closing_C)) switch { var __e1ǀqueried => ", emitted, StringComparison.Ordinal);
        Assert.EndsWith("source.Select((int x) => __e3ǀqueried(new Probe.Maker<Probe.Split<C>>(__e1ǀqueried))) }) })", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATypeTestCSharpAnswersAloneInAQuery_StaysWhereItIsWritten()
    {
        Assert.Equal("source.Select((int x) => held is string)",
            Emit(Query("System.Linq.IQueryable", Test(new TypeTestPattern(HandBuiltModel.Node(), shapes.String, binding: null)))));
    }

    private ConstructedType Close(IMistType argument)
    {
        return model.TypeInterner.GetOrCreateConstructedType(built.DeclaringType!, [Construct(split, argument)]);
    }

    private static NewExpression Create(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private static IsPatternExpression Test(TypeTestPattern pattern, Expression? tested = null)
    {
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", UnknownType.Instance));
        return new IsPatternExpression(HandBuiltModel.Node(), tested ?? held, pattern, new StructType("Boolean", "Standard", new Scope(null), null, null));
    }

    private InvocationExpression Query(string source, Expression result, string parameter = "x")
    {
        return Select(Source(source), Lambda(parameter, result, null, result.Type));
    }

    private LambdaExpression Lambda(string parameter, Expression? result, Block? body, IMistType returned)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable(parameter, shapes.Integer)], result, body, isStatic: false, new FunctionType([shapes.Integer], returned));
    }

    private static LocalReferenceExpression Source(string type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", Sequence(type)));
    }

    private static AbstractType Sequence(string type)
    {
        var dot = type.LastIndexOf('.');
        return new AbstractType(type[(dot + 1)..], type[..dot], new Scope(null), null, null);
    }

    private static InvocationExpression Select(Expression receiver, LambdaExpression lambda, IMistType? result = null, bool isConditional = false)
    {
        var select = new Method("Select", result ?? receiver.Type, [new Parameter("selector", lambda.Type)], default)
        {
            DeclaringBlock = new ExtensionBlock("source", "System.Linq", new Scope(null), null) { ResolvedReceiverType = receiver.Type },
        };
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Select", select.ReturnType, isConditional: isConditional), [lambda], select.ReturnType, select, [lambda.Type]);
    }

    private static UnionType Optional(IMistType type)
    {
        return new UnionType([type, new StructType("Void", "Standard", new Scope(null), null, null)]);
    }

    private string Emit(Expression expression)
    {
        return Emit(writer => BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag()));
    }

    private string Emit(Action<CSharpWriter> emit)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shapes.Types.OfType<DeclaredType>());
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([s, caller], [built], [s, caller], [s, caller], [built], placedParameters: [s, caller]);
        using var zeroed = ZeroedFactories.Enter(model);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        emit(writer);
        return writer.ToString();
    }
}