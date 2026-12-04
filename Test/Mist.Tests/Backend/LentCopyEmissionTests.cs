using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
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