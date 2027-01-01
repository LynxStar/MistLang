using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> AbstractPureIndexerImplementedImpurely()
    {
        var contract = Contract("IGrid");
        contract.IndexersList.Add(new Indexer(Integer, [new Parameter("i", Integer)], Pure) { DeclaringType = contract, Getter = new PropertyAccessor() });
        var grid = Implementer("Grid", contract, declared: true);
        grid.IndexersList.Add(new Indexer(Integer, [new Parameter("i", Integer)], Public)
        {
            DeclaringType = grid,
            Getter = new PropertyAccessor { Body = Returning(StaticRead(ticks)) },
        });
        return model.Analyze(new ConformanceAnalyzer(), types: [contract, grid]);
    }

    public IReadOnlyList<Diagnostic> LocalAbstractMemberImplementedImpurely()
    {
        var sink = Contract("Sink");
        _ = Method(sink, "Add", unit, Local, null, Input("n", Integer));
        var loud = Implementer("Loud", sink, declared: true);
        _ = Method(loud, "Add", unit, Public, HandBuiltModel.Block(WriteStatic(ticks)), Input("n", Integer));
        return model.Analyze(new ConformanceAnalyzer(), types: [sink, loud]);
    }

    public IReadOnlyList<Diagnostic> PureAbstractMemberImplementedImpurely()
    {
        var shape = Contract("Shape");
        _ = Method(shape, "Area", Integer, Pure, null);
        var noisy = Implementer("Noisy", shape, declared: true);
        _ = Method(noisy, "Area", Integer, Public, Returning(StaticRead(ticks)));
        return model.Analyze(new ConformanceAnalyzer(), types: [shape, noisy]);
    }

    public IReadOnlyList<Diagnostic> OwnedSlotAnsweredByAnUnownedReturn()
    {
        var contract = Contract("IMaker");
        contract.MethodsList.Add(new Method("Make", box, [], Pure) { DeclaringType = contract, ReturnOwnership = OwnershipKind.Owned });
        var maker = Implementer("Maker", contract, declared: true);
        _ = Method(maker, "Make", box, Pure, Returning(Literal(box)));
        return model.Analyze(new ConformanceAnalyzer(), types: [contract, maker]);
    }

    public IReadOnlyList<Diagnostic> DefaultEntryNotConsistent()
    {
        var holder = HandBuiltModel.Class("Box");
        _ = Field(holder, "N", Integer);
        holder.ConstructorsList.Add(new Constructor("Box", holder, [new Parameter("n", Integer)], Public) { DeclaringType = holder, Body = HandBuiltModel.Block() });
        holder.DefaultBlock = new DefaultBlock([new DefaultValueEntry("N", StaticRead(ticks, 37))], new DefaultBlockDeclarationNode());
        return model.Analyze(new PurityAnalyzer(), types: [holder]);
    }

    public IReadOnlyList<Diagnostic> DefaultInitializerNotConsistent()
    {
        var holder = HandBuiltModel.Class("Box");
        var seeded = Field(holder, "N", Integer);
        seeded.Initializer = StaticRead(ticks, 37);
        return model.Analyze(new PurityAnalyzer(), types: [holder]);
    }

    public IReadOnlyList<Diagnostic> GenericTypeTestInstantiatedWithAPureFunctionType()
    {
        var coerce = Method(probe, "Coerce", UnknownType.Instance, Static, null);
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        coerce.TypeParametersList.Add(parameter);
        var u = Input("u", UnknownType.Instance);
        var test = new IsPatternExpression(Node(), Ref(u), new TypeTestPattern(Node(), parameter, new LocalVariable("t", parameter)), boolean);
        model.Model.ConstructorConstraintClosures.RecordMethod(coerce, [Function(pure: true, Integer)], TypeSubstitution.Empty, Node(37));
        return model.Analyze(new PatternAnalyzer(), test, owner: probe, member: coerce);
    }

    public IReadOnlyList<Diagnostic> PureFunctionTypeTestedAtRuntime()
    {
        var o = new LocalVariable("o", model.Type("Object"));
        var reader = Function(pure: true, Integer);
        var test = new IsPatternExpression(Node(), Ref(o), new TypeTestPattern(Node(37), reader, new LocalVariable("r", reader)), boolean);
        return model.Analyze(new PatternAnalyzer(), test);
    }

    public IReadOnlyList<Diagnostic> PlainFuncToPureFunc()
    {
        var plain = new LocalVariable("plain", Function(pure: false, Integer, Integer));
        var promised = new LocalVariable("promised", Function(pure: true, Integer, Integer));
        return model.Analyze(new AssignabilityAnalyzer(), new LocalDeclarationStatement(promised, Ref(plain, 37)));
    }

    public IReadOnlyList<Diagnostic> ClrDelegateToPureFunc()
    {
        var multicast = new ClassType("MulticastDelegate", "System", new Scope(null), null, null);
        var predicate = new ClassType("Predicate<>", "System", new Scope(null), null, null) { BaseType = multicast };
        var element = new TypeParameter("T", 0, predicate.Scope, predicate);
        predicate.TypeParametersList.Add(element);
        predicate.MethodsList.Add(new Method("Invoke", boolean, [new Parameter("obj", element)], Public with { IsClrProjected = true }) { DeclaringType = predicate });
        var positive = new LocalVariable("positive", model.Interner.GetOrCreateConstructedType(predicate, [Integer]));
        var promised = new LocalVariable("promised", Function(pure: true, boolean, Integer));
        return model.Analyze(new AssignabilityAnalyzer(), new LocalDeclarationStatement(promised, Ref(positive, 37)));
    }

    public IReadOnlyList<Diagnostic> ConstructorAssignsAnotherInstancesReadonlyField()
    {
        var (locked, k) = Locked();
        var other = Input("other", locked);
        var v = Input("v", Integer);
        var constructor = new Constructor("Box", locked, [other.Parameter!, v.Parameter!], Public)
        {
            DeclaringType = locked,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(Access(Ref(other), k, 37), Ref(v)))),
        };
        locked.ConstructorsList.Add(constructor);
        return Judge(new ReadonlyAnalyzer(), constructor);
    }

    public IReadOnlyList<Diagnostic> ConstructorOfAnotherTypeAssignsAReadonlyField()
    {
        var (locked, k) = Locked();
        var hacker = HandBuiltModel.Class("Hacker");
        var b = Input("b", locked);
        var constructor = new Constructor("Hacker", hacker, [b.Parameter!], Public)
        {
            DeclaringType = hacker,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(Access(Ref(b), k, 37), Literal(Integer, 99L)))),
        };
        hacker.ConstructorsList.Add(constructor);
        return Judge(new ReadonlyAnalyzer(), constructor);
    }

    public IReadOnlyList<Diagnostic> OwnedReturnOfThis()
    {
        var owned = HandBuiltModel.OwnedClass("Box");
        var same = new Method("Same", owned, [], Public)
        {
            DeclaringType = owned,
            DeclaredThisTier = ThisTier.Borrowed,
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(new ReturnStatement(new ThisExpression(Node(37), owned), owned)),
        };
        owned.MethodsList.Add(same);
        return Judge(new OwnershipCheckAnalyzer(), same);
    }

    public IReadOnlyList<Diagnostic> ReadonlyFieldPassedByRef()
    {
        var (locked, k) = Locked();
        var slot = new Parameter("slot", Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var set = new Method("Set", unit, [slot], Static) { DeclaringType = locked };
        var twist = Method(locked, "Twist", unit, Public,
            HandBuiltModel.Block(new ExpressionStatement(Call(set, null, 0, new FieldReferenceExpression(Node(37), k)))));
        return Judge(new PositionAnalyzer(), twist);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodCallsAMutableConversionOperator()
    {
        var wrapped = HandBuiltModel.Class("Wrapped");
        var conversion = new CastOperator(wrapped, new Parameter("b", box), false, Static)
        {
            DeclaringType = wrapped,
            Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(wrapped), wrapped)),
        };
        wrapped.CastOperatorsList.Add(conversion);
        var b = Input("b", box);
        var m = Method(probe, "M", Integer, ReadonlyStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("w", wrapped),
                new CastExpression(Node(37), Ref(b), wrapped, [new ConversionFunction(conversion, box, wrapped)], wrapped)),
            new ReturnStatement(Literal(Integer, 1L), Integer)), b);
        return Judge(new ReadonlyAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodIteratesAnImpureCollection()
    {
        var (declared, loop) = ImpureLoop();
        var sum = Method(probe, "Sum", Integer, Public with { IsReadonly = true },
            HandBuiltModel.Block(declared, loop, new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new ReadonlyAnalyzer(), sum);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodReadsAMutableGetterInAPropertyPattern()
    {
        var sensor = HandBuiltModel.Class("Cell");
        var level = new Property("Level", Integer, Public)
        {
            DeclaringType = sensor,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(StaticRead(ticks), Integer)) },
        };
        sensor.PropertiesList.Add(level);
        var c = Input("c", sensor);
        var pattern = new PropertyPattern(Node(), sensor,
            [new PropertySubpattern(Node(37), "Level", new ComparisonPattern(Node(), Integer, ComparisonKind.Equal, Literal(Integer, 1L)), Integer, new PropertyResult(level, sensor, []))]);
        var m = Method(probe, "M", Integer, ReadonlyStatic, HandBuiltModel.Block(
            new ExpressionStatement(new IsPatternExpression(Node(), Ref(c), pattern, boolean)),
            new ReturnStatement(Literal(Integer, 0L), Integer)), c);
        return Judge(new ReadonlyAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodRunsAMutableSetterThroughAnObjectInitializer()
    {
        var sensor = HandBuiltModel.Class("Cell");
        var stored = Field(sensor, "level", Integer);
        var level = new Property("Level", Integer, Public)
        {
            DeclaringType = sensor,
            Getter = new PropertyAccessor { Body = Returning(new FieldReferenceExpression(Node(), stored)) },
            Setter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), stored), Literal(Integer, 1L))), WriteStatic(ticks)),
            },
        };
        sensor.PropertiesList.Add(level);
        var entry = new ObjectInitializerAssignment(Node(37), "Level", Literal(Integer, 3L), Integer, member: new PropertyResult(level, sensor, []));
        var m = Method(probe, "M", Integer, ReadonlyStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("c", sensor), new NewExpression(Node(), sensor, [], PureConstructor(sensor), [entry], [])),
            new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new ReadonlyAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodWritesAnElementOfAnArrayParameter()
    {
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [Integer, model.Interner.GetOrCreateUnknownValue(Integer)]);
        var a = Input("a", array);
        var fill = Method(probe, "Fill", Integer, ReadonlyStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new IndexExpression(Node(37), Ref(a), Literal(Integer, 0L), Integer), Literal(Integer, 5L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), a);
        return Judge(new ReadonlyAnalyzer(), fill);
    }

    public IReadOnlyList<Diagnostic> ReadonlyMethodWritesThroughARefParameter()
    {
        var x = Input("x", Integer, isRef: true);
        var set = Method(probe, "Set", Integer, ReadonlyStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(Ref(x, 37), Literal(Integer, 5L))),
            new ReturnStatement(Ref(x), Integer)), x);
        return Judge(new ReadonlyAnalyzer(), set);
    }

    private (ClassType Box, Field K) Locked()
    {
        var locked = HandBuiltModel.Class("Box");
        return (locked, Field(locked, "K", Integer, isReadonly: true));
    }
}