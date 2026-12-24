using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    private ConstructedType Close(IMistType argument)
    {
        return model.TypeInterner.GetOrCreateConstructedType(built.DeclaringType!, [Construct(split, argument)]);
    }

    private static NewExpression Create(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private InvocationExpression Query(string source, Expression result)
    {
        var dot = source.LastIndexOf('.');
        var sequence = new AbstractType(source[(dot + 1)..], source[..dot], new Scope(null), null, null);
        var function = new FunctionType([shapes.Integer], result.Type);
        var select = new Method("Select", sequence, [new Parameter("selector", function)], default)
        {
            DeclaringBlock = new ExtensionBlock("source", "System.Linq", new Scope(null), null) { ResolvedReceiverType = sequence },
        };
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("x", shapes.Integer)], result, null, isStatic: false, function);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", sequence));
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Select", sequence), [lambda], sequence, select, [function]);
    }

    private static UnionType Optional(IMistType type)
    {
        return new UnionType([type, new StructType("Void", "Standard", new Scope(null), null, null)]);
    }

    private string Emit(Expression expression)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shapes.Types.OfType<DeclaredType>());
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([s, caller], [built], [s, caller], [s, caller], [built], placedParameters: [s, caller]);
        using var zeroed = ZeroedFactories.Enter(model);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        return writer.ToString();
    }
}