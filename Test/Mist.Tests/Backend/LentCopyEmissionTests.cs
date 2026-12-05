using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LentCopyEmissionTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void BorrowingConversionClonesStoredOperandsAndDemandsTheirConstruction(bool implicitly, bool fresh)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var target = model.Type("Int32");
        var node = HandBuiltModel.Node();
        var source = fresh ? (Expression)new NewExpression(node, type, [], null, [], []) : CloneFragments.Ref(new LocalVariable("value", type));
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var conversion = new CastOperator(target, parameter, implicitly, default);
        var function = new ConversionFunction(conversion, type, target);
        Expression cast = implicitly ? new ImplicitConversionExpression(node, source, target, [function])
            : new CastExpression(node, source, target, [function], target);
        Root(model, cast);

        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal(!fresh, CloneDemand.Constructs((StructType)type));
        Assert.Equal(!fresh, BodyEmitter.Render(cast, new DiagnosticBag()).Contains("value.__CopyOwned()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("borrowed", "mixed", false, true)]
    [InlineData("borrowed", "mixed", true, false)]
    [InlineData("borrowed", "plain", false, false)]
    [InlineData("frozen", "mixed", false, false)]
    [InlineData("borrowed ref", "mixed", false, false)]
    [InlineData("readonly ref", "mixed", false, false)]
    public void ACallClonesOnlyAStoredStructBorrowedByValue(string tier, string shape, bool fresh, bool cloned)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed(shape);
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.DerivedClone = new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, IsDerivedClone = true };
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, tier)], default);
        var argument = fresh ? (Expression)new NewExpression(HandBuiltModel.Node(), type, [], null, [], []) : CloneFragments.Ref(new LocalVariable("value", type));
        var call = CloneFragments.Call(callee, null, 0, argument);
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal(cloned, CloneDemand.Emits(structure));
        Assert.Equal(cloned, BodyEmitter.Render(call, new DiagnosticBag()).Contains("value.Clone()", StringComparison.Ordinal));
    }

    [Fact]
    public void ADeclaredCloneSuppliesTheBorrowedCopy()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", type)));
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.False(CloneDemand.Emits(structure));
        Assert.Equal("Change(value.Clone())", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInaccessibleCloneDoesNotMakeAnExistingCallUncompilable(bool field)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        var declaring = field ? (ConcreteType)structure.FieldsList.Single(slot => slot.Name == "Own").Type : structure;
        declaring.MethodsList.Add(new Method("Clone", declaring, [], CloneFragments.Public with { Accessibility = Accessibility.Private }) { DeclaringType = declaring });
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", type)));
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.False(CloneDemand.Emits(structure));
        Assert.Equal("Change(value)", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("borrowed", "owned struct", true)]
    [InlineData("borrowed", "linear struct", false)]
    [InlineData("borrowed", "affine struct", false)]
    [InlineData("borrowed", "owned class", false)]
    [InlineData("frozen", "owned struct", false)]
    [InlineData("borrowed ref", "owned struct", false)]
    public void OnlyTheCalleeHoldingAStructCopyReleasesIt(string tier, string shape, bool released)
    {
        var model = new HandBuiltModel();
        var type = (ConcreteType)LendingConventionTests.Type(shape);
        if(shape == "owned struct")
        {
            var (structure, clones) = StructCopyDecisionTests.Mixed("mixed");
            type = (ConcreteType)structure;
            model.Model.Clones = clones;
            var field = (ConcreteType)type.FieldsList.Single(slot => slot.Name == "Own").Type;
            field.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = field, Body = HandBuiltModel.Block() });
        }
        else
        {
            type.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = type, Body = HandBuiltModel.Block() });
        }

        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, tier)], default)
        {
            Body = HandBuiltModel.Block(),
        };

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(callee, callee.Body, writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Equal(released ? 1 : 0, emitted.Split("p.Drop();", StringSplitOptions.None).Length - 1);
        Assert.Equal(released, emitted.Contains("finally", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitDropDischargesTheBorrowedCopyOnThePathsThatReachIt(bool conditional)
    {
        var fragments = new LifetimeFragments();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        fragments.Model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", fragments.Void, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var drop = LifetimeFragments.Run(LifetimeFragments.DropOf(LifetimeFragments.Ref(parameter)));
        var body = HandBuiltModel.Block(conditional ? fragments.If(HandBuiltModel.Block(drop)) : drop);
        var method = fragments.Function("Take", body, parameter);

        using var demand = CloneDemand.Enter(fragments.Model.Model);
        var emitted = LifetimeFragments.EmittedMethod(method);

        if(conditional)
        {
            Assert.Contains("var __e1 = true;", emitted, StringComparison.Ordinal);
            Assert.Contains("MistOwnership.HandedLocation(ref p, ref __e1).Drop();", emitted, StringComparison.Ordinal);
            Assert.Contains("finally", emitted, StringComparison.Ordinal);
            Assert.Contains("if (__e1)", emitted, StringComparison.Ordinal);
            Assert.Contains("p.Drop();", emitted, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("p.Drop();", emitted);
        }
    }

    [Fact]
    public void PassingTheLeaseOnDoesNotDischargeTheBorrowedCopy()
    {
        var fragments = new LifetimeFragments();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        fragments.Model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", fragments.Void, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var forwarding = fragments.Function("Forward", HandBuiltModel.Block(), LendingConventionTests.Declared(type, "borrowed"));
        var call = fragments.Call(forwarding, LifetimeFragments.Ref(parameter));
        var method = fragments.Function("Take", HandBuiltModel.Block(LifetimeFragments.Run(call)), parameter);

        using var demand = CloneDemand.Enter(fragments.Model.Model);
        var emitted = LifetimeFragments.EmittedMethod(method);

        Assert.Contains("finally", emitted, StringComparison.Ordinal);
        Assert.Contains("p.Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Handed", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorWithoutCallSiteCloningDoesNotReleaseTheLender()
    {
        var model = new HandBuiltModel();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var op = new Operator(OperatorKind.Plus, type, [LendingConventionTests.Declared(type, "borrowed")], default) { Body = HandBuiltModel.Block() };

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(op, op.Body, writer, new DiagnosticBag());

        Assert.DoesNotContain("p.Drop();", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void APrivateVoidDropCanReleaseTheCopyWithoutAnInaccessibleCall()
    {
        var model = new HandBuiltModel();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        model.Model.Clones = clones;
        var structure = (StructType)type;
        var returns = new StructType("Void", "Standard", new Scope(null), null, null);
        structure.MethodsList.Add(new Method("Drop", returns, [], CloneFragments.Public with { Accessibility = Accessibility.Private }) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var callee = new Method("Change", returns, [LendingConventionTests.Declared(type, "borrowed")], default) { Body = HandBuiltModel.Block() };

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(callee, callee.Body, writer, new DiagnosticBag());

        Assert.Contains("MistOwnership.Released(p);", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("p.Drop();", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOpenOwnedArgumentLendsThroughItsClosingCopy()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "HolderExtensions",
            ResolvedReceiverType = HandBuiltModel.Class("Holder"),
        };
        block.TypeParametersList.Add(open);
        var callee = new Method("Read", model.Type("Void"), [parameter], new MemberModifiers { IsStatic = true }) { DeclaringBlock = block };
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", open)));
        Root(model, call);
        var caller = new Method("Forward", model.Type("Void"), [], default);
        caller.TypeParametersList.Add(open);
        model.Model.ConstructorConstraintClosures.RecordMethod(caller, [type], TypeSubstitution.Empty.With(open, type), call.Node);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal("HolderExtensions.Read<T>(MistOwnership.LendCopy(value))", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.True(CloneDemand.Constructs((StructType)type));
    }

    [Fact]
    public void TheRuntimeLendsAndReturnsTheSameSlotAndFindsTheOwnedCopyMethod()
    {
        var writer = new CSharpWriter();
        LifetimeLowering.Emit(writer);
        var emitted = writer.ToString().ReplaceLineEndings("\n");

        Assert.Contains("ref T Lent<T>(ref T slot, T value, scoped ref bool owned) where T : allows ref struct\n    {\n        slot = value;\n        owned = true;\n        return ref slot;", emitted, StringComparison.Ordinal);
        Assert.Contains("ref T Lent<T>(ref T slot, T value) where T : allows ref struct\n    {\n        slot = value;\n        return ref slot;", emitted, StringComparison.Ordinal);
        Assert.Contains($"typeof(T).GetMethod(\"{StructCopyEmitter.MethodName}\"", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATrackedFreshArgumentLendsTheSlotTheCallerReleases()
    {
        var model = new HandBuiltModel();
        var type = (StructType)LendingConventionTests.Type("linear struct");
        var returns = model.Type("Void");
        type.MethodsList.Add(new Method("Drop", returns, [], CloneFragments.Public) { DeclaringType = type, Body = HandBuiltModel.Block() });
        var callee = new Method("Stamp", returns, [LendingConventionTests.Declared(type, "borrowed")], default);
        var fresh = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var call = CloneFragments.Call(callee, null, 0, fresh);
        var body = HandBuiltModel.Block(new ExpressionStatement(call));
        using var lifetimes = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);

        var emitted = LifetimeFragments.Emitted(body);

        Assert.Matches(@"Stamp\(ref MistOwnership\.Lent\(ref (__e\d+), new Ticket\(\), ref __e\d+\)\);[\s\S]*\1\.Drop\(\);", emitted);
    }

    private static void Root(HandBuiltModel model, Expression expression)
    {
        var assembly = model.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", model.Type("Void"), [], CloneFragments.Public)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(expression)),
            },
        });
    }
}