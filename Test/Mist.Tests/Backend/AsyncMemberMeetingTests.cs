using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncMemberMeetingTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType meter = HandBuiltModel.Struct("Meter");
    private readonly CSharpWriter writer = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly Field count;

    public AsyncMemberMeetingTests()
    {
        count = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(count);
        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.AddRange([meter, f.Box, f.Sink]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StructAccessorUsesItsReceiversStorageWhenItWrites(bool setter)
    {
        var property = new Property("Level", f.Int32, default)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(setter ? Ref(count) : Add(Ref(count), f.Call(f.Risky)))) },
            Setter = setter ? new PropertyAccessor { Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))) } : null,
        };
        meter.PropertiesList.Add(property);
        var local = f.Local("m", meter);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), property.Name, f.Int32, member: new PropertyResult(property, meter, []));
        var use = setter ? (Expression)new AssignmentExpression(access.Node, access, Number(5), f.Int32) : access;
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        PropertyEmitter.Emit(property, false, readonlyGetter: setter, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(local, Fresh(meter)), Run(use)), writer, diagnostics);

        var code = Result();
        if(setter)
        {
            Assert.Contains("StrongBox<Meter> @this, int value", code);
            Assert.Contains("@this.Value.Count = await Sink.Risky()", code);
            Assert.Contains("await Meter.__Set_Level_0(m, 5)", code);
            Assert.Contains("readonly int Level", code);
            Assert.DoesNotContain("readonly get", code);
        }
        else
        {
            Assert.Contains("Meter @this)", code);
            Assert.Contains("@this.Count + await Sink.Risky()", code);
            Assert.Contains("await Meter.__Get_Level_0(m)", code);
            Assert.DoesNotContain("StrongBox", code);
        }
    }

    [Fact]
    public void ConstructorAndSubsequentWriterEachReceiveTheStorageTheyInitialize()
    {
        var n = new Parameter("n", f.Int32);
        var bump = new Method("Bump", f.Void, [], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))),
        };
        var node = HandBuiltModel.Node();
        var initialize = new InvocationExpression(node, new MethodReferenceExpression(node, bump), [], f.Void, bump, []);
        var ctor = new Constructor("Meter", meter, [n], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, Ref(n))), Run(initialize)),
        };
        meter.ConstructorsList.Add(ctor);
        meter.MethodsList.Add(bump);
        var m = f.Local("m", meter);
        var creation = new NewExpression(node, meter, [Number(4)], ctor, [], [f.Int32]);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Ref(m), bump.Name, f.Void), [], f.Void, bump, []);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        ConstructorEmitter.Emit(ctor, meter, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(m, creation), Run(call)), writer, diagnostics);

        var code = Result();
        Assert.Contains("await Meter.Bump(@this)", code);
        Assert.Contains("return @this.Value;", code);
        Assert.Contains("m.Value = await Meter.__Create_Meter_0(4)", code);
        Assert.Contains("await Meter.Bump(m)", code);
    }

    [Fact]
    public void RefParameterReceivesTheAwaitedOperatorResultInItsCell()
    {
        var left = new Parameter("left", meter);
        var op = new Operator(OperatorKind.Plus, meter, [left, new Parameter("right", meter)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Return(Ref(left))),
        };
        meter.OperatorsList.Add(op);
        var target = ByRef("m", meter);
        var value = new Parameter("d", meter);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Ref(target), BinaryOperatorKind.Add, Ref(value), meter)
        {
            Operator = op,
            ParameterTypes = [meter, meter],
        };
        var add = f.Function("Add", HandBuiltModel.Block(Run(new AssignmentExpression(sum.Node, Ref(target), sum, meter))), target, value);
        f.Sink.MethodsList.Add(add);
        var m = f.Local("m", meter);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        MethodEmitter.Emit(add, false, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(m, Fresh(meter)), Run(f.Call(add, Ref(m), Ref(m)))), writer, diagnostics);

        var code = Result();
        Assert.Contains("StrongBox<Meter> m, Meter d", code);
        Assert.Contains("m.Value = (await Meter.__Operator_0(m.Value, d))", code);
        Assert.Contains("await Sink.Add(m, m.Value)", code);
    }

    [Fact]
    public void ConstructorRefParameterIsSharedByCallerFactoryAndInitializer()
    {
        var n = ByRef("n", f.Int32);
        var ctor = new Constructor("Box", f.Box, [n], default)
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(n), f.Call(f.Risky), f.Int32))),
        };
        f.Box.ConstructorsList.Add(ctor);
        var local = f.Local("n", f.Int32);
        var creation = new NewExpression(HandBuiltModel.Node(), f.Box, [Ref(local)], ctor, [], [f.Int32]);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        ConstructorEmitter.Emit(ctor, f.Box, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(local, Number(4)), Run(creation)), writer, diagnostics);

        var code = Result();
        Assert.Contains("__Create_Box_0(global::System.Runtime.CompilerServices.StrongBox<int> n)", code);
        Assert.Contains("await @this.__Initialize_Box_0(n)", code);
        Assert.Contains("n.Value = await Sink.Risky()", code);
        Assert.Contains("await Box.__Create_Box_0(n)", code);
    }

    [Fact]
    public void ResumedRefLocalNamesTheOwnerInsideTheCellPassedToTheAwaitedCall()
    {
        var n = f.Local("n", f.Int32);
        var alias = new LocalVariable("r", f.Int32) { IsRef = true };
        var bump = f.Function("Bump", HandBuiltModel.Block(Run(f.Call(f.Risky))), ByRef("n", f.Int32));
        f.Sink.MethodsList.Add(bump);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(n, Number(3)), Declare(alias, Ref(n)), Run(f.Call(bump, Ref(n))),
            Run(Assign(alias, Add(Ref(alias), Number(1)))), Return(Ref(alias))), writer, diagnostics);

        var code = Result();
        Assert.Contains("StrongBox<int>", code);
        Assert.Contains("await Sink.Bump(n)", code);
        Assert.Contains("n.Value = n.Value + 1", code);
        Assert.Contains("return n.Value;", code);
        Assert.DoesNotContain("ref int r", code);
    }

    private string Result()
    {
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static Parameter ByRef(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
    }

    private Expression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }

    private Expression Add(Expression left, Expression right)
    {
        return new BinaryExpression(left.Node, left, BinaryOperatorKind.Add, right, f.Int32);
    }
}