using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncConstructionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlySuspendingConstructionUsesAFactory(bool asynchronous)
    {
        var owner = HandBuiltModel.Class("Reader");
        var ctor = new Constructor("Reader", owner, [], new MemberModifiers { IsAsync = asynchronous });

        Assert.Equal(asynchronous, AsyncConstruction.Applies(ctor));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void FactoryCompletesInitializationOfTheReturnedInstance(bool valueType)
    {
        var owner = valueType ? (ConcreteType)HandBuiltModel.Struct("Meter") : HandBuiltModel.Class("Reader");
        var constructor = Constructor(owner);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains($"__Create_{owner.Name}_0(int n)", code);
        Assert.Contains(valueType ? "return this;" : "return @this;", code);
        Assert.Contains(valueType ? ").__Initialize_Meter_0(n)" : "await @this.__Initialize_Reader_0(n)", code);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DerivedInitializationAwaitsTheBaseOnTheSameReceiver()
    {
        var parent = HandBuiltModel.Class("Base");
        var owner = HandBuiltModel.Class("Derived", parent);
        var constructor = Constructor(owner, ConstructorChainKind.Base);
        constructor.ChainedConstructor = Constructor(parent);
        constructor.ChainArgumentsList.Add(HandBuiltModel.Literal(new HandBuiltModel().Type("Int32"), 4));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("await base.__Initialize_Base_0(4);", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SynchronousConstructorContractsReportAtTheDeclaration(bool isStatic, bool parameterless)
    {
        var owner = HandBuiltModel.Class("Reader");
        var constructor = new Constructor("Reader", owner, parameterless ? [] : [new Parameter("x", owner)],
            new MemberModifiers { IsAsync = true, IsStatic = isStatic })
        { Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node(17) };
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, owner, new CSharpWriter(), diagnostics);

        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAwaitInsideASynchronousDelegateDoesNotChangeItsEnclosingConstructor()
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Class("Reader");
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], LifetimeFragments.Drop(new LocalVariable("pending", f.Task)), null, false, new FunctionType([], f.Int32));
        var constructor = new Constructor(owner.Name, owner, [], default) { DeclaringType = owner, Body = HandBuiltModel.Block(LifetimeFragments.Run(lambda)) };
        owner.ConstructorsList.Add(constructor);
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(constructor);

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.False(AsyncConstruction.Applies(constructor));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ReceiverIndependentReadonlyAssignmentCommitsTheAwaitedValueInANativeConstructor()
    {
        var f = new LifetimeFragments();
        f.Int32.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var owner = HandBuiltModel.Class("Reader");
        var field = new Field("Seen", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var ctor = new Constructor("Reader", owner, [new Parameter("n", f.Int32)], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(target.Node, target, f.Call(f.Risky), f.Int32))),
        };
        owner.ConstructorsList.Add(ctor);
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(owner);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, false, writer, diagnostics);
        ConstructorEmitter.Emit(ctor, owner, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("readonly int Seen;", code);
        Assert.Contains("private Reader(__Allocation_Reader_0 _, int value)", code);
        Assert.Contains("this.Seen = value;", code);
        Assert.Contains(" = await ", code);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFieldInitializerCannotAwaitAFactory()
    {
        var owner = HandBuiltModel.Class("Reader");
        var ctor = Constructor(owner);
        var creation = new NewExpression(HandBuiltModel.Node(40), owner, [HandBuiltModel.Literal(ctor.ParametersList[0].Type, 4)], ctor, [], null);
        var diagnostics = new DiagnosticBag();

        _ = StatementHost.Emit(creation, "Initialize", owner, [], new CSharpWriter(), diagnostics);

        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    private static Constructor Constructor(ConcreteType owner, ConstructorChainKind chain = ConstructorChainKind.None)
    {
        return new Constructor(owner.Name, owner, [new Parameter("n", new HandBuiltModel().Type("Int32"))],
            new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            ChainKind = chain,
            Body = HandBuiltModel.Block(),
        };
    }
}