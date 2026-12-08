using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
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