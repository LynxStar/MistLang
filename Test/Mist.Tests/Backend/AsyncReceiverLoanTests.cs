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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncReceiverLoanTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType meter = HandBuiltModel.Struct("Meter");
    private readonly CSharpWriter writer = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly Field count;
    private readonly Field kept;
    private readonly Field many;
    private readonly CompilationUnit unit = new() { SourcePath = "meter.mist" };

    public AsyncReceiverLoanTests()
    {
        count = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(count);
        kept = new Field("kept", meter, default, default) { DeclaringType = f.Box };
        many = new Field("many", ArrayOf(meter), default, default) { DeclaringType = f.Box };
        f.Box.FieldsList.AddRange([kept, many]);
        unit.Types.AddRange([meter, f.Box, f.Sink]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFieldAndAnElementLendTheirOwnStorageToAWritingMember(bool rebinds)
    {
        var raise = Raise(rebinds);
        var use = Use(Run(CallOn(Ref(kept), raise)), Run(CallOn(Element(), raise)));

        Emit(raise, use);

        var code = Result();
        Assert.Contains("Raise(MistAsyncLoan<Meter> @this)", code);
        Assert.Contains("Meter.Raise(new MistAsyncLoan<Meter>(() => ref this.kept))", code);
        Assert.Matches(@"Meter\.Raise\(new MistAsyncLoan<Meter>\(.*MistArrayLocation\.Capture\(this\.many, 0\).*\(\) => ref (\w+)\.Array\[\1\.Index\]", code);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AFieldOfAClassHeldByTheCallerIsLentFromTheInstanceHeldWhenTheCallBegan(bool inStruct, bool rebinds)
    {
        ConcreteType owner = inStruct ? HandBuiltModel.Struct("Own") : HandBuiltModel.Class("Own");
        var inner = new Field("inner", f.Box, default, default) { DeclaringType = owner };
        owner.FieldsList.Add(inner);
        unit.Types.Add(owner);
        var raise = Raise(rebinds);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(inner), "kept", meter, member: new FieldResult(kept, f.Box, []));

        Emit(raise, Use(owner, Run(CallOn(receiver, raise))));

        var code = Result();
        Assert.Matches(@"Meter\.Raise\(new MistAsyncLoan<Meter>\(\(\(\(this\.inner \?\? throw .*\) is var (\w+) \? .*\(\) => ref \1\.kept\)", code);
        Assert.DoesNotContain("=> ref this", code);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AFieldTypedByAParameterBoundToAClassIsLentFromTheInstanceHeldWhenTheCallBegan(bool inStruct, bool throughAnotherParameter)
    {
        ConcreteType owner = inStruct ? HandBuiltModel.Struct("Own") : HandBuiltModel.Class("Own");
        var inner = new Field("inner", Bounded(owner, throughAnotherParameter ? Bounded(owner, f.Box) : f.Box), default, default) { DeclaringType = owner };
        owner.FieldsList.Add(inner);
        unit.Types.Add(owner);
        var raise = Raise(rebinds: true);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(inner), "kept", meter, member: new FieldResult(kept, f.Box, []));

        Emit(raise, Use(owner, Run(CallOn(receiver, raise))));

        var code = Result();
        Assert.Matches(@"Meter\.Raise\(new MistAsyncLoan<Meter>\(\(\(\(this\.inner \?\? throw .*\) is var (\w+) \? .*\(\) => ref \1\.kept\)", code);
        Assert.DoesNotContain("=> ref this", code);
    }

    [Fact]
    public void AReadonlyFieldKeepsTheInstanceCallOfAMemberThatWritesOnlyThroughARebind()
    {
        var solid = new Field("solid", meter, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(solid);
        var raise = Raise(rebinds: true);

        Emit(raise, Use(Run(CallOn(Ref(solid), raise))));

        var code = Result();
        Assert.Contains("this.solid.Raise();", code);
        Assert.Contains("new System.Runtime.CompilerServices.StrongBox<Meter>(this)", code);
    }

    [Fact]
    public void ALocalLendsItsCellToAMemberThatWritesOnlyThroughARebind()
    {
        var raise = Raise(rebinds: true);
        var spot = f.Local("spot", meter);

        Emit(raise, Use(Declare(spot, Fresh(meter)), Run(CallOn(Ref(spot), raise))));

        var code = Result();
        Assert.Contains("Meter.Raise(spot)", code);
        Assert.Contains("StrongBox<Meter> @this)", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGetterThatWritesOnlyThroughARebindTakesTheFieldOrACopyOfAReadonlyOne(bool isReadonly)
    {
        var level = new Property("Level", f.Int32, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = meter,
            Getter = new() { Body = HandBuiltModel.Block([.. Bind(rebinds: true), Run(f.Call(f.Risky)), Return(Ref(count))]) },
        };
        meter.PropertiesList.Add(level);
        var field = new Field("probe", meter, default, new MemberModifiers { IsReadonly = isReadonly }) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var use = Use(Declare(f.Local("seen", f.Int32), new MemberAccessExpression(HandBuiltModel.Node(), Ref(field), "Level", f.Int32, member: new PropertyResult(level, meter, []))));

        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        MethodEmitter.Emit(use, false, writer, diagnostics, f.Box);

        Assert.Contains(isReadonly ? "StrongBox<Meter>(this.probe)" : "() => ref this.probe", Result());
    }

    [Fact]
    public void AnAwaitedValueIsStoredThroughALoanOnlyAfterItArrives()
    {
        var raise = Raise(rebinds: false, Run(Store(count, f.Call(f.Risky))));

        Emit(raise, Use(Run(CallOn(Ref(kept), raise))));

        Assert.Matches(@"int (\w+) = await Sink\.Risky\(\);\s+@this\.Value\.Count = \1;", Result());
    }

    [Theory]
    [InlineData("store awaited", false)]
    [InlineData("store awaited sum", false)]
    [InlineData("store awaited where absent", false)]
    [InlineData("compound awaited", false)]
    [InlineData("compound", false)]
    [InlineData("read then await", false)]
    [InlineData("compound awaited on an object held as a parameter's type", false)]
    [InlineData("own call with awaited argument", false)]
    [InlineData("own call that also lends the field", true)]
    [InlineData("own call", false)]
    [InlineData("own call that also lends a local", false)]
    [InlineData("own call that also lends a returned reference", true)]
    [InlineData("function value that takes the field", false)]
    [InlineData("function value that lends the field", true)]
    [InlineData("parameter list that takes the field", false)]
    [InlineData("own call that returns a reference", true)]
    [InlineData("own indexer", false)]
    [InlineData("own indexer at an awaited index", false)]
    [InlineData("own indexer whose accessor awaits", true)]
    [InlineData("slice", false)]
    [InlineData("flag", false)]
    [InlineData("exchange", false)]
    [InlineData("whole", false)]
    public void OnlyStorageHeldWhileTheExpressionSuspendsRulesOutALoan(string shape, bool holds)
    {
        var plus = new Method("Plus", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = meter };
        var move = new Method("Move", f.Int32, [new Parameter("from", f.Int32, new ParameterModifier(false, true, default, ByRefDirection.Ref)), new Parameter("n", f.Int32)], default) { DeclaringType = meter };
        var level = new Field("Level", f.Int32, default, default) { DeclaringType = f.Box };
        var held = new Field("held", Bounded(meter, f.Box), default, default) { DeclaringType = meter };
        var onObject = new MemberAccessExpression(HandBuiltModel.Node(), Ref(held), "Level", f.Int32, member: new FieldResult(level, f.Box, []));
        var own = new ThisExpression(HandBuiltModel.Node(), meter);
        var at = new Method("At", f.Int32, [new Parameter("n", f.Int32)], new MemberModifiers { IsRef = true }) { DeclaringType = meter };
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(f.Call(f.Risky))) };
        var indexer = new Indexer(f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = meter, Setter = shape.EndsWith("accessor awaits", StringComparison.Ordinal) ? setter : new() };
        meter.IndexersList.Add(indexer);
        IndexExpression indexed(Expression index)
        {
            return new IndexExpression(HandBuiltModel.Node(), own, index, f.Int32) { Indexer = indexer };
        }

        var total = new Method("Total", f.Int32, [new Parameter("each", ArrayOf(f.Int32)) { IsFlattened = true }], new MemberModifiers { IsStatic = true }) { DeclaringType = meter };

        Expression expression = shape switch
        {
            "own call that also lends a local" => CallOn(own, move, Ref(f.Local("spare", f.Int32)), f.Call(f.Risky)),
            "own call that also lends a returned reference" => CallOn(own, move, CallOn(own, at, Number(1)), f.Call(f.Risky)),
            "function value that takes the field" => Invoked(plus, Ref(count), f.Call(f.Risky)),
            "function value that lends the field" => Invoked(move, Ref(count), f.Call(f.Risky)),
            "parameter list that takes the field" => new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), total),
                [Number(1), Ref(count), f.Call(f.Risky)], f.Int32, total, null),
            "own call that returns a reference" => CallOn(own, at, f.Call(f.Risky)),
            "own indexer" or "own indexer whose accessor awaits" => new AssignmentExpression(HandBuiltModel.Node(), indexed(Number(1)), f.Call(f.Risky), f.Int32),
            "own indexer at an awaited index" => Compound(indexed(f.Call(f.Risky)), Number(1)),
            "slice" => new IndexExpression(HandBuiltModel.Node(), own, f.Call(f.Risky), f.Int32),
            "flag" => Compound(Ref(count), new FlagChangeExpression(HandBuiltModel.Node(), f.Call(f.Risky), Number(1), new EnumType("Marks", "probe", null, null, null), f.Int32)),
            "exchange" => new SwapExpression(HandBuiltModel.Node(), Ref(count), new IndexExpression(HandBuiltModel.Node(), Ref(many), f.Call(f.Risky), f.Int32), f.Void),
            "whole" => new AssignmentExpression(HandBuiltModel.Node(), own, f.Call(f.Risky), meter),
            "store awaited" => Store(count, f.Call(f.Risky)),
            "store awaited sum" => Store(count, Add(Number(1), f.Call(f.Risky))),
            "store awaited where absent" => new AssignmentExpression(HandBuiltModel.Node(), Ref(count), f.Call(f.Risky), f.Int32, isCoalescing: true),
            "own call that also lends the field" => CallOn(new ThisExpression(HandBuiltModel.Node(), meter), move, Ref(count), f.Call(f.Risky)),
            "compound awaited" => Compound(Ref(count), f.Call(f.Risky)),
            "compound" => Compound(Ref(count), Number(1)),
            "compound awaited on an object held as a parameter's type" => Compound(onObject, f.Call(f.Risky)),
            "read then await" => Add(Ref(count), f.Call(f.Risky)),
            "own call with awaited argument" => CallOn(new ThisExpression(HandBuiltModel.Node(), meter), plus, f.Call(f.Risky)),
            _ => CallOn(new ThisExpression(HandBuiltModel.Node(), meter), plus, Number(1)),
        };
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.Equal(holds, AsyncReceiverLoans.HoldsReceiver(HandBuiltModel.Block(Run(expression))));
    }

    private static TypeParameter Bounded(ConcreteType owner, IMistType bound)
    {
        var parameter = new TypeParameter($"T{owner.TypeParametersList.Count}", owner.TypeParametersList.Count, owner.Scope, owner);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private Statement[] Bind(bool rebinds)
    {
        var own = f.Local("own", f.Int32);
        var slot = new LocalVariable("slot", f.Int32) { IsRef = true };
        Statement[] bind = rebinds
            ? [Declare(own, Number(1)), Declare(slot, Ref(own)), new RefRebindStatement(HandBuiltModel.Node(), Ref(slot), Ref(count))]
            : [Declare(slot, Ref(count))];
        return [.. bind, Run(Assign(slot, Number(5)))];
    }

    private Method Raise(bool rebinds, params Statement[] after)
    {
        var raise = new Method("Raise", f.Void, [], new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block([.. Bind(rebinds), .. after]),
            DeclarationNode = HandBuiltModel.Node(),
        };
        meter.MethodsList.Add(raise);
        return raise;
    }

    private Method Use(params Statement[] statements)
    {
        return Use(f.Box, statements);
    }

    private Method Use(MemberType owner, params Statement[] statements)
    {
        var use = new Method("Show", f.Void, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(statements),
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.MethodsList.Add(use);
        return use;
    }

    private void Emit(Method raise, Method use)
    {
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        MethodEmitter.Emit(raise, false, writer, diagnostics, meter);
        MethodEmitter.Emit(use, false, writer, diagnostics, use.DeclaringType);
    }

    private static InvocationExpression CallOn(Expression receiver, Method method, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private InvocationExpression Invoked(Method invoke, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("function", f.Int32)), arguments, f.Int32, null, null) { InvokeMethod = invoke };
    }

    private IMistType ArrayOf(IMistType element)
    {
        return f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [element, f.Model.Interner.GetOrCreateUnknownValue(f.Int32)]);
    }

    private IndexExpression Element()
    {
        return new IndexExpression(HandBuiltModel.Node(), Ref(many), Number(0), meter);
    }

    private CompoundAssignmentExpression Compound(Expression target, Expression value)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None);
    }

    private BinaryExpression Add(Expression left, Expression right)
    {
        return new BinaryExpression(left.Node, left, BinaryOperatorKind.Add, right, f.Int32);
    }

    private Expression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }

    private string Result()
    {
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}