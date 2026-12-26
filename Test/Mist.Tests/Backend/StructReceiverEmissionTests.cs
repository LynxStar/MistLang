using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructReceiverEmissionTests
{
    [Theory]
    [InlineData(ThisTier.Borrowed, "ref ")]
    [InlineData(ThisTier.Frozen, "")]
    public void ExplicitAndSiblingCallsPassTheSameReceiver(ThisTier level, string keyword)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var receiver = new LocalVariable("self", type) { IsReceiver = true };
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = receiver,
        };
        var method = new Method("Tick", new HandBuiltModel().Type("Void"), [], default) { DeclaringBlock = block };
        var explicitCall = CloneFragments.Call(method, CloneFragments.Ref(receiver), 0);
        var bareCall = CloneFragments.Call(method, null, 0);
        var diagnostics = new DiagnosticBag();
        using var signatures = StructReceivers.Enter(For(method, level));
        using var inside = ReceiverSpelling.EnterExtension(block);

        Assert.Equal($"GaugeExtensions.Tick({keyword}self)", BodyEmitter.Render(explicitCall, diagnostics));
        Assert.Equal($"GaugeExtensions.Tick({keyword}self)", BodyEmitter.Render(bareCall, diagnostics));
    }

    [Fact]
    public void ASequencedSwitchReceiverLendsTheSelectedArmToTheCarrier()
    {
        var node = HandBuiltModel.Node();
        var built = new HandBuiltModel();
        var boolean = built.Type("Boolean");
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = built.Model.AddStandardAssembly() };
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        };
        var tick = new Method("Tick", unit, [], default) { DeclaringBlock = block };
        var home = HandBuiltModel.Class("Probe");
        var effect = new Method("Effect", unit, [], new MemberModifiers { IsStatic = true }) { DeclaringType = home };
        var storage = new Method("Storage", type, [new Parameter("unit", unit)], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = home };
        var run = new InvocationExpression(node, new MethodReferenceExpression(node, effect), [], unit, effect, []);
        var left = new InvocationExpression(node, new MethodReferenceExpression(node, storage), [run], type, storage, [unit]);
        var right = CloneFragments.Ref(new LocalVariable("right", type));
        var select = CloneFragments.Ref(new LocalVariable("first", boolean));
        var selection = new SwitchExpression(node, select,
        [
            new SwitchArm(node, new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)), null, left),
            new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, right),
        ], type);
        var call = CloneFragments.Call(tick, selection, 0);
        var writer = new CSharpWriter();

        using var signatures = StructReceivers.Enter(For(tick, ThisTier.Borrowed));
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(call, null, writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains("scoped ref Gauge __e1 = ref System.Runtime.CompilerServices.Unsafe.NullRef<Gauge>();", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)case true:.*Effect\(\);\s+__e1 = ref .*Storage\(Standard.Void.Instance\);", emitted);
        Assert.Contains("__e1 = ref right;", emitted, StringComparison.Ordinal);
        Assert.Contains("GaugeExtensions.Tick(ref __e1);", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "__e1[0].Bump(Next())")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e1[0], Next())")]
    public void AConditionalCallLendsItsPayloadOnlyWhenPresent(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var call = ConditionalBump(built, extension, out _);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));

        BodyEmitter.ResetTemporaries();
        Assert.Equal($"(MistOwnership.PresentPayload(ref maybe) is {{ IsEmpty: false }} __e1 ? {presentCall} : default(int?))",
            BodyEmitter.Render(call, diagnostics));

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(call, null, writer, diagnostics);
        Assert.Equal($"if (MistOwnership.PresentPayload(ref maybe) is {{ IsEmpty: false }} __e1)\n{{\n    {presentCall};\n}}\n", writer.ToString().ReplaceLineEndings("\n"));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("struct", "(MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 ? __e1[0].Hit() : default(int?))")]
    [InlineData("abstract", "(MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 ? __e1[0].Hit() : default(int?))")]
    [InlineData("keeps its receiver", "maybe?.Hit()")]
    [InlineData("readonly struct", "maybe?.Hit()")]
    [InlineData("readonly local", "maybe?.Hit()")]
    [InlineData("temporary", "Make()?.Hit()")]
    public void AnOrdinaryStructIsLentToAMemberThatMayWriteIt(string receiver, string expected)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var type = new StructType("S", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = receiver == "readonly struct" } };
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null);
        MemberType declaring = receiver == "abstract" ? new AbstractType("IHit", "Probe", new Scope(null), null, null) : type;
        var hit = new Method("Hit", integer, [], default) { DeclaringType = declaring };
        var optional = new UnionType([type, built.Type("Void")]);
        var make = new Method("Make", optional, [], new MemberModifiers { IsStatic = true });
        Expression maybe = receiver == "temporary"
            ? new InvocationExpression(node, new MethodReferenceExpression(node, make), [], optional, make, [])
            : CloneFragments.Ref(new LocalVariable("maybe", optional) { IsReadonly = receiver == "readonly local" });
        var call = new InvocationExpression(node, new MemberAccessExpression(node, maybe, "Hit", integer, isConditional: true), [],
            new UnionType([integer, built.Type("Void")]), hit, []);
        var signature = MemberSignature.Nothing with { Level = receiver == "abstract" ? ThisTier.Borrowed : ThisTier.None, Readonly = receiver == "keeps its receiver" };
        using var signatures = StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature> { [hit] = signature },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        BodyEmitter.ResetTemporaries();

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("property", false, "(MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 ? __e1[0].Next : default(int?))")]
    [InlineData("property", true, "maybe?.Next")]
    [InlineData("method", false, "(MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 ? __e1[0].Next() : default(int?))")]
    [InlineData("method", true, "maybe?.Next()")]
    public void AnOrdinaryStructIsLentToAGetterOnTheSameAnswerAsToAMethod(string kind, bool keeps, string expected)
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var type = new StructType("S", "Probe", new Scope(null), null, null);
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null);
        var optional = new UnionType([type, built.Type("Void")]);
        var result = new UnionType([integer, built.Type("Void")]);
        var method = new Method("Next", integer, [], default) { DeclaringType = type };
        var property = new Property("Next", integer, default) { DeclaringType = type, Getter = new PropertyAccessor() };
        var maybe = CloneFragments.Ref(new LocalVariable("maybe", optional));
        Expression use = kind == "property"
            ? new MemberAccessExpression(node, maybe, "Next", result, isConditional: true, member: new PropertyResult(property, type, []))
            : new InvocationExpression(node, new MemberAccessExpression(node, maybe, "Next", integer, isConditional: true), [], result, method, []);
        var signature = MemberSignature.Nothing with { Readonly = keeps };
        using var signatures = StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature> { [method] = signature },
            new Dictionary<object, MemberSignature> { [property] = signature }, new Dictionary<object, MemberSignature>()));

        BodyEmitter.ResetTemporaries();

        Assert.Equal(expected, BodyEmitter.Render(use, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbsentReceiverGivesAUnionResultItsVoidConstituent(bool awaitsArgument)
    {
        var built = new HandBuiltModel();
        var result = new UnionType([built.Type("Int32"), built.Type("String"), built.Type("Void")]);
        var call = ConditionalBump(built, extension: false, out var next, result);
        if(awaitsArgument)
        {
            built.Model.TaskDrops.RecordDrop(next);
        }

        call = new InvocationExpression(call.Node, call.Receiver, call.Arguments, result, call.Method, call.ParameterTypes);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, new DiagnosticBag());

        var carrier = TypeNameEmitter.Emit(result);
        Assert.Contains($"({carrier})Standard.Void.Instance", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("default", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "__e2[0].Bump(__e3)")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e2[0], __e3)")]
    public void AConditionalCallReachesTheLocalPayloadAfterAnAwaitingArgument(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var call = ConditionalBump(built, extension, out var next);
        built.Model.TaskDrops.RecordDrop(next);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        Assert.Equal($$"""
            int? __e1 = default;
            if (maybe is not null)
            {
                int __e3 = await Next();
                if (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e2)
                {
                    __e1 = {{presentCall}};
                }
            }
            return __e1;

            """, writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnAwaitingArgumentKeepsTheTemporaryReceiverInItsCleanupSlot()
    {
        var built = new HandBuiltModel();
        var call = ConditionalBump(built, extension: true, out var next, temporaryReceiver: true);
        built.Model.TaskDrops.RecordDrop(next);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        using var lifetime = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        var held = LifetimeLowering.Hold(((MemberAccessExpression)call.Receiver).Receiver, writer);

        BodyEmitter.EmitSequenced(call, null, writer, diagnostics);

        var emitted = writer.ToString();
        Assert.Contains($"if ({held.Temp} is not null)", emitted, StringComparison.Ordinal);
        Assert.Contains($"if (MistOwnership.PresentPayload(ref {held.Temp}) is {{ IsEmpty: false }} __e3)", emitted, StringComparison.Ordinal);
        Assert.Contains("GaugeExtensions.Bump(ref __e3[0], ", emitted, StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "__e2[0].Bump(__e4)")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e2[0], __e4)")]
    public void AValueProducingConditionalCallKeepsTheFieldLocationAcrossAnAwait(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var call = ConditionalBump(built, extension, out var next, fieldOwner: HandBuiltModel.Class("Holder"));
        built.Model.TaskDrops.RecordDrop(next);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        Assert.Equal($$"""
            int? __e1 = default;
            var __e3 = (holder ?? throw new System.NullReferenceException());
            if (__e3.Item is not null)
            {
                int __e4 = await Next();
                if (MistOwnership.PresentPayload(ref __e3.Item) is { IsEmpty: false } __e2)
                {
                    __e1 = {{presentCall}};
                }
            }
            return __e1;

            """, writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AChainedConditionalCallSelectsTheOptionalFieldInPlace(bool extension, bool awaitsArgument)
    {
        var built = new HandBuiltModel();
        var holder = HandBuiltModel.Class("Holder");
        var call = ConditionalBump(built, extension, out var next, fieldOwner: holder, conditionalField: true);
        if(awaitsArgument)
        {
            built.Model.TaskDrops.RecordDrop(next);
        }

        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        if(awaitsArgument)
        {
            var present = extension ? "GaugeExtensions.Bump(ref __e2[0], __e4)" : "__e2[0].Bump(__e4)";
            Assert.Equal($$"""
                int? __e1 = default;
                if (holder is { } __e3 && __e3.Item is not null)
                {
                    int __e4 = await Next();
                    if (MistOwnership.PresentPayload(ref __e3.Item) is { IsEmpty: false } __e2)
                    {
                        __e1 = {{present}};
                    }
                }
                return __e1;

                """, writer.ToString());
        }
        else
        {
            var present = extension ? "GaugeExtensions.Bump(ref __e1[0], Next())" : "__e1[0].Bump(Next())";
            Assert.Equal($"return (holder is {{ }} __e2 && MistOwnership.PresentPayload(ref __e2.Item) is {{ IsEmpty: false }} __e1 ? {present} : default(int?));\n",
                writer.ToString().ReplaceLineEndings("\n"));
        }

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void AChainedConditionalCallKeepsTheFieldInsideAnOptionalStruct(bool extension, bool awaitsArgument, bool nested)
    {
        var built = new HandBuiltModel();
        var holder = HandBuiltModel.OwnedStruct("Holder");
        Expression? fieldReceiver = null;
        if(nested)
        {
            var outer = HandBuiltModel.OwnedStruct("Outer");
            var outerLocation = CloneFragments.Ref(new LocalVariable("outer", new UnionType([outer, built.Type("Void")])));
            var inner = new Field("Inner", new UnionType([holder, built.Type("Void")]), OwnershipKind.Owned, default) { DeclaringType = outer };
            fieldReceiver = new MemberAccessExpression(HandBuiltModel.Node(), outerLocation, inner.Name, inner.Type,
                isConditional: true, member: new FieldResult(inner, outer, []));
        }

        var call = ConditionalBump(built, extension, out var next, fieldOwner: holder, conditionalField: true, fieldReceiver: fieldReceiver);
        if(awaitsArgument)
        {
            built.Model.TaskDrops.RecordDrop(next);
        }

        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        if(awaitsArgument)
        {
            var inner = "MistOwnership.PresentPayload(ref outer)[0].Inner";
            var guard = nested ? $"outer is not null && {inner} is not null" : "holder is not null";
            var slot = $"MistOwnership.PresentPayload(ref {(nested ? inner : "holder")})[0].Item";
            var present = extension ? "GaugeExtensions.Bump(ref __e2[0], __e3)" : "__e2[0].Bump(__e3)";
            Assert.Equal($$"""
                int? __e1 = default;
                if ({{guard}} && {{slot}} is not null)
                {
                    int __e3 = await Next();
                    var __e2 = {{guard}} ? MistOwnership.PresentPayload(ref {{slot}}) : default;
                    if (!__e2.IsEmpty)
                    {
                        __e1 = {{present}};
                    }
                }
                return __e1;

                """, writer.ToString());
        }
        else
        {
            var guard = nested
                ? "MistOwnership.PresentPayload(ref outer) is { IsEmpty: false } __e2 && MistOwnership.PresentPayload(ref __e2[0].Inner) is { IsEmpty: false } __e3 && MistOwnership.PresentPayload(ref __e3[0].Item)"
                : "MistOwnership.PresentPayload(ref holder) is { IsEmpty: false } __e2 && MistOwnership.PresentPayload(ref __e2[0].Item)";
            var present = extension ? "GaugeExtensions.Bump(ref __e1[0], Next())" : "__e1[0].Bump(Next())";
            Assert.Contains(guard,
                writer.ToString(), StringComparison.Ordinal);
            Assert.Contains(present, writer.ToString(), StringComparison.Ordinal);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "__e2[0].Bump(__e3, __e4)")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e2[0], __e3, __e4)")]
    public void AConditionalCallReacquiresTheLocalStructFieldAfterAllArgumentEffects(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var call = ConditionalBump(built, extension, out var next, fieldOwner: holder, trailingParameter: new Parameter("last", built.Type("Int32")));
        built.Model.TaskDrops.RecordDrop(next);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        Assert.Equal($$"""
            int? __e1 = default;
            if (holder.Item is not null)
            {
                int __e3 = await Next();
                int __e4 = Last();
                if (MistOwnership.PresentPayload(ref holder.Item) is { IsEmpty: false } __e2)
                {
                    __e1 = {{presentCall}};
                }
            }
            return __e1;

            """, writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "__e2[0].Bump(__e3, __e4)")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e2[0], __e3, __e4)")]
    public void AConditionalCallReleasesTheOwnedArgumentWhenTheReceiverIsCleared(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var owned = new LifetimeFragments().DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var parameter = new Parameter("last", owned, new ParameterModifier(false, false, OwnershipKind.Owned));
        var call = ConditionalBump(built, extension, out var next, trailingParameter: parameter);
        built.Model.TaskDrops.RecordDrop(next);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        Assert.Contains($$"""
                Value __e4 = Last();
                if (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e2)
                {
                    __e1 = {{presentCall}};
                }
                else
                {
                    __e4.Drop();
                }
            """, writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false, false, "__e3[0].Bump(__e4, __e5)")]
    [InlineData(true, false, false, "GaugeExtensions.Bump(ref __e3[0], __e4, __e5)")]
    [InlineData(false, true, false, "__e3[0].Bump(__e4, __e5)")]
    [InlineData(true, true, false, "GaugeExtensions.Bump(ref __e3[0], __e4, __e5)")]
    [InlineData(false, true, true, "__e3[0].Bump(__e4, __e5)")]
    [InlineData(true, true, true, "GaugeExtensions.Bump(ref __e3[0], __e4, __e5)")]
    public void AnAwaitingConditionalCallStaysAtItsInitializerEntry(bool extension, bool initOnly, bool required, string presentCall)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var span = SizedSequenceTypes.SpanOf(integer, 1);
        var node = HandBuiltModel.Node();
        var scratch = CloneFragments.Ref(new LocalVariable("scratch", span));
        var read = new IndexExpression(node, scratch, HandBuiltModel.Literal(integer, 0), integer);
        var call = ConditionalBump(built, extension, out var next, firstArgument: read);
        built.Model.TaskDrops.RecordDrop(next);
        var previous = new Method("Previous", integer, [], new MemberModifiers { IsStatic = true });
        var first = new InvocationExpression(node, new MethodReferenceExpression(node, previous), [], integer, previous, []);
        var result = HandBuiltModel.Class("Result");
        var second = new Property("Second", call.Type, default)
        {
            DeclaringType = result,
            Setter = new PropertyAccessor { IsInit = initOnly },
        };
        Constructor? constructor = null;
        if(required)
        {
            var markerType = new ClassType("RequiredMemberAttribute", "System.Runtime.CompilerServices", new Scope(null), null, null);
            var marker = new AttributeData(markerType, [], []);
            result.AttributesList.Add(marker);
            second.AttributesList.Add(marker);
            result.PropertiesList.Add(second);
            constructor = new Constructor(result.Name, result, [], default) { DeclaringType = result };
        }

        var creation = new NewExpression(node, result, [], constructor,
        [
            new ObjectInitializerAssignment(node, "First", first, integer),
            new ObjectInitializerAssignment(node, "Second", call, call.Type, member: new PropertyResult(second, result, [])),
        ], []);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        var diagnostics = new DiagnosticBag();
        using var initializers = new InitializerAccessors(diagnostics);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(creation, "return ", writer, diagnostics);

        var writeSecond = initOnly ? "global::__MistInitializerAccess.__Initialize_Probe_Result_set_Second(__e1, __e2);" : "__e1.Second = __e2;";
        var construct = required ? "global::__MistInitializerAccess.__Initialize_Probe_Result_new()" : "new Result()";
        Assert.Equal($$"""
            Result __e1 = {{construct}};
            __e1.First = Previous();
            int? __e2 = default;
            if (maybe is not null)
            {
                int __e4 = scratch[0];
                int __e5 = await Next();
                if (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e3)
                {
                    __e2 = {{presentCall}};
                }
            }
            {{writeSecond}}
            return __e1;

            """, writer.ToString());
        var files = new GeneratedFiles();
        initializers.Emit("", files);
        Assert.Equal(initOnly ? 1 : 0, files.Count);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAwaitingConditionalCallEntersAPrivateReadonlyPropertyFromInsideTheBody()
    {
        var built = new HandBuiltModel();
        var node = HandBuiltModel.Node();
        var call = ConditionalBump(built, extension: false, out var next);
        built.Model.TaskDrops.RecordDrop(next);
        var program = HandBuiltModel.Class("Program");
        var result = new ClassType("Result", "Probe", program.Scope, program, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Private } };
        var score = new Property("Score", call.Type, new MemberModifiers { IsReadonly = true }) { DeclaringType = result, Setter = new PropertyAccessor { IsAuto = true } };
        result.PropertiesList.Add(score);
        var creation = new NewExpression(node, result, [], null, [new ObjectInitializerAssignment(node, "Score", call, call.Type, member: new PropertyResult(score, result, []))], []);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);
        using var setters = ReadonlySetters.Enter([program, result], built.Interner);
        var diagnostics = new DiagnosticBag();
        using var initializers = new InitializerAccessors(diagnostics);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(creation, "return ", writer, diagnostics);

        Assert.Contains($"MistInitializerWrites.Set<{TypeNameEmitter.Emit(result)}, {TypeNameEmitter.Emit(call.Type)}>(__e1, \"Score\", __e2);", writer.ToString(), StringComparison.Ordinal);
        var files = new GeneratedFiles();
        initializers.Emit("", files);
        Assert.Equal(0, files.Count);
    }

    [Theory]
    [InlineData(false, "__e2[0].Bump(Standard.Void.Instance)")]
    [InlineData(true, "GaugeExtensions.Bump(ref __e2[0], Standard.Void.Instance)")]
    public void AUnitArgumentKeepsTheConditionalFieldReceiverInPlace(bool extension, string presentCall)
    {
        var built = new HandBuiltModel();
        var call = ConditionalBump(built, extension, out _, fieldOwner: HandBuiltModel.Class("Holder"), argumentType: built.Type("Void"));
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", writer, diagnostics);

        Assert.Equal($$"""
            int? __e1 = default;
            if (MistOwnership.PresentPayload(ref holder.Item) is { IsEmpty: false } __e2)
            {
                Next();
                __e1 = {{presentCall}};
            }
            return __e1;

            """, writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AConditionalCallReleasesItsDiscardedResultInThePresentBranch()
    {
        var built = new HandBuiltModel();
        var result = new LifetimeFragments().DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var call = ConditionalBump(built, extension: false, out _, result);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(call);
        using var signatures = StructReceivers.Enter(For(call.Method!, ThisTier.Borrowed));
        using var lifetime = LifetimeLowering.Enter(plan);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, null, writer, diagnostics);

        Assert.Equal("if (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1)\n{\n    Value? __e2 = __e1[0].Bump(Next());\n    __e2?.Drop();\n}\n", writer.ToString().ReplaceLineEndings("\n"));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static InvocationExpression ConditionalBump(
        HandBuiltModel built, bool extension, out Method next, IMistType? result = null, bool temporaryReceiver = false,
        MemberType? fieldOwner = null, IMistType? argumentType = null, Parameter? trailingParameter = null,
        bool conditionalField = false, Expression? firstArgument = null, Expression? fieldReceiver = null)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var integer = new StructType("Int32", "Standard", new Scope(null), null, null);
        argumentType ??= integer;
        ExtensionBlock? block = null;
        if(extension)
        {
            block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
            {
                CarrierName = "GaugeExtensions",
                ResolvedReceiverType = type,
                Receiver = new LocalVariable("self", type) { IsReceiver = true },
            };
        }

        result ??= integer;
        var parameters = new List<Parameter> { new("amount", argumentType) };
        var bump = new Method("Bump", result, parameters, default)
        {
            DeclaringType = extension ? null : type,
            DeclaringBlock = block,
        };
        var node = HandBuiltModel.Node();
        next = new Method("Next", argumentType, [], new MemberModifiers { IsStatic = true });
        var arguments = new List<Expression> { new InvocationExpression(node, new MethodReferenceExpression(node, next), [], argumentType, next, []) };
        if(firstArgument is not null)
        {
            arguments.Insert(0, firstArgument);
            parameters.Insert(0, new Parameter("first", firstArgument.Type));
        }

        if(trailingParameter is not null)
        {
            var last = new Method("Last", trailingParameter.Type, [], new MemberModifiers { IsStatic = true });
            parameters.Add(trailingParameter);
            arguments.Add(new InvocationExpression(node, new MethodReferenceExpression(node, last), [], last.ReturnType, last, []));
        }

        var optional = new UnionType([type, built.Type("Void")]);
        var make = new Method("Make", optional, [], new MemberModifiers { IsStatic = true });
        Expression maybe = temporaryReceiver
            ? new InvocationExpression(node, new MethodReferenceExpression(node, make), [], optional, make, [])
            : CloneFragments.Ref(new LocalVariable("maybe", optional));
        if(fieldOwner is not null)
        {
            var item = new Field("Item", optional, OwnershipKind.Owned, default) { DeclaringType = fieldOwner };
            var holderType = conditionalField ? new UnionType([fieldOwner, built.Type("Void")]) : (IMistType)fieldOwner;
            maybe = new MemberAccessExpression(node, fieldReceiver ?? CloneFragments.Ref(new LocalVariable("holder", holderType)),
                item.Name, optional, isConditional: conditionalField, member: new FieldResult(item, fieldOwner, []));
        }

        var access = new MemberAccessExpression(node, maybe, "Bump", result, isConditional: true);
        return new InvocationExpression(node, access, arguments, new UnionType([result, built.Type("Void")]), bump,
            parameters.Select(parameter => parameter.Type).ToList());
    }

    [Fact]
    public void NestedReceiverSpellingRestoresTheOuterQualifier()
    {
        var outer = HandBuiltModel.OwnedStruct("Outer");
        var inner = HandBuiltModel.OwnedStruct("Inner");
        using var receiver = ReceiverSpelling.Enter(outer, qualifiesEveryMember: true);
        using(ReceiverSpelling.Enter(inner))
        {
            Assert.Equal("", ReceiverSpelling.Qualifier(outer, isStatic: false));
        }

        Assert.Equal("@this.", ReceiverSpelling.Qualifier(outer, isStatic: false));
    }

    private static Signatures For(Method method, ThisTier level)
    {
        return new Signatures(new Dictionary<object, MemberSignature> { [method] = MemberSignature.Nothing with { Level = level } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
    }
}