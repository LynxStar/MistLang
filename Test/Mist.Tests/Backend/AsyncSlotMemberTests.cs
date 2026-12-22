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
public sealed class AsyncSlotMemberTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "method", "await Sink.Risky()")]
    [InlineData(true, "method", "await Sink.Risky()")]
    [InlineData(false, "constructor", "await Box.__Create_Box_0(")]
    [InlineData(true, "constructor", "await Box.__Create_Box_0(")]
    [InlineData(false, "property", "await box.__Get_Level_0(")]
    [InlineData(true, "property", "await box.__Get_Level_0(")]
    [InlineData(false, "indexer", "await box.__Get_Item_0(")]
    [InlineData(true, "indexer", "await box.__Get_Item_0(")]
    [InlineData(false, "operator", "await Box.__Operator_0(")]
    [InlineData(true, "operator", "await Box.__Operator_0(")]
    [InlineData(false, "conversion", "await Box.__Convert_0(")]
    [InlineData(true, "conversion", "await Box.__Convert_0(")]
    public void AwaitingSlotMembersUseTheExistingBridge(bool structure, string form, string awaited)
    {
        ConcreteType meter = structure ? HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Meter");
        var count = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(count);
        var contract = new AbstractType("IBump", "", meter.Scope, null, null);
        contract.MethodsList.Add(new Method("Bump", f.Void, [], default) { DeclaringType = contract });
        meter.BaseAbstractTypes.Add(contract);

        var box = f.Local("box", f.Box);
        var operation = Operation(form, box);
        var value = form == "constructor"
            ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(box), "Value", f.Int32, member: new FieldResult(f.Box.FieldsList.Single(), f.Box, []))
            : operation;
        var implementation = new Method("Bump", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = meter,
            Body = form == "constructor"
                ? HandBuiltModel.Block(Declare(box, operation), Run(Store(count, value)))
                : form == "method"
                    ? HandBuiltModel.Block(Run(Store(count, value)))
                    : HandBuiltModel.Block(Declare(box, new NewExpression(HandBuiltModel.Node(), f.Box, [], null, [], [])), Run(Store(count, value))),
        };
        meter.MethodsList.Add(implementation);
        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.AddRange([meter, f.Box, f.Sink]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        Assert.True(AsyncPromotion.IsPromoted(implementation));
        Assert.False(AsyncMemberUses.Refused(f.Model.Model, diagnostics));
        MethodEmitter.Emit(implementation, false, writer, diagnostics, meter);
        var emitted = true;
        AsyncSlotBridgeEmitter.Emit(meter, writer, diagnostics, ref emitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains(awaited, code);
        if(structure)
        {
            Assert.Contains("""
                void IBump.Bump()
                {
                    var __slotCell = new System.Runtime.CompilerServices.StrongBox<Meter>(this);
                    Meter.Bump(__slotCell).GetAwaiter().GetResult();
                    this = __slotCell.Value;
                }
                """, code);
        }
        else
        {
            Assert.Contains("void IBump.Bump() => this.Bump().GetAwaiter().GetResult();", code);
        }
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ReturningSlotCompletesOnceAndCopiesBackOnlyForALocatedStruct(bool structure, bool writes, bool native)
    {
        ConcreteType meter = structure ? HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Meter");
        var field = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(field);
        var contract = new AbstractType(native ? "IComparable<>" : "ICounter", native ? "System" : "", meter.Scope, null, null);
        if(native)
        {
            contract.Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);
            contract.TypeParametersList.Add(new TypeParameter("T", 0, contract.Scope, contract));
        }

        var parameter = new Parameter("__slotCell", f.Int32);
        var name = native ? "CompareTo" : "Next";
        var slot = new Method(name, f.Int32, [parameter], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        meter.BaseAbstractTypes.Add(native ? new ConstructedType(contract, [f.Int32]) : contract);
        var source = new Method(name, f.Int32, [new Parameter("n", f.Int32)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = meter,
            Body = writes
                ? HandBuiltModel.Block(Run(Store(field, f.Call(f.Risky))), Return(Ref(field)))
                : HandBuiltModel.Block(Return(Ref(field))),
        };
        meter.MethodsList.Add(source);
        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.Add(meter);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(source);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var emitted = false;

        AsyncSlotBridgeEmitter.Emit(meter, writer, diagnostics, ref emitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString().Trim();
        if(structure && writes)
        {
            var interfaceName = native ? "System.IComparable<int>" : "ICounter";
            Assert.Equal($$"""
                int {{interfaceName}}.{{name}}(int __slotCell)
                {
                    var __slotCell_ = new System.Runtime.CompilerServices.StrongBox<Meter>(this);
                    var __slotResult = Meter.{{name}}(__slotCell_, __slotCell).GetAwaiter().GetResult();
                    this = __slotCell_.Value;
                    return __slotResult;
                }
                """, code);
        }
        else
        {
            Assert.Equal("int ICounter.Next(int __slotCell) => this.Next(__slotCell).GetAwaiter().GetResult();", code);
        }
    }

    private Expression Operation(string form, LocalVariable box)
    {
        var node = HandBuiltModel.Node();
        var body = HandBuiltModel.Block(Return(f.Call(f.Risky)));
        var receiver = Ref(box);
        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public };
        var parameter = new Parameter("box", f.Box);
        switch(form)
        {
            case "method":
                return f.Call(f.Risky);
            case "constructor":
                var field = new Field("Value", f.Int32, default, default) { DeclaringType = f.Box };
                f.Box.FieldsList.Add(field);
                var constructor = new Constructor("Box", f.Box, [], default)
                {
                    DeclaringType = f.Box,
                    Body = HandBuiltModel.Block(Run(Store(field, f.Call(f.Risky)))),
                };
                f.Box.ConstructorsList.Add(constructor);
                return new NewExpression(node, f.Box, [], constructor, [], []);
            case "property":
                var property = new Property("Level", f.Int32, default)
                {
                    DeclaringType = f.Box,
                    Getter = new PropertyAccessor { Body = body },
                };
                f.Box.PropertiesList.Add(property);
                return new MemberAccessExpression(node, receiver, property.Name, f.Int32, member: new PropertyResult(property, f.Box, []));
            case "indexer":
                var item = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default)
                {
                    DeclaringType = f.Box,
                    Getter = new PropertyAccessor { Body = body },
                };
                f.Box.IndexersList.Add(item);
                return new IndexExpression(node, receiver, HandBuiltModel.Literal(f.Int32, 1L), f.Int32) { Indexer = item };
            case "operator":
                var op = new Operator(OperatorKind.Plus, f.Int32, [parameter, new Parameter("n", f.Int32)], modifiers)
                {
                    DeclaringType = f.Box,
                    Body = body,
                };
                f.Box.OperatorsList.Add(op);
                return new BinaryExpression(node, receiver, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Int32)
                {
                    Operator = op,
                    ParameterTypes = [f.Box, f.Int32],
                };
            case "conversion":
                var cast = new CastOperator(f.Int32, parameter, false, modifiers) { DeclaringType = f.Box, Body = body };
                f.Box.CastOperatorsList.Add(cast);
                return new CastExpression(node, receiver, f.Int32, [new ConversionFunction(cast, f.Box, f.Int32)], f.Int32);
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }
    }
}