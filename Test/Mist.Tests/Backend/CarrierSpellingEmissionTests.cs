using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Calls and installs whose C# spelling differs from Mist's: a bare call of an extension block's instance sibling names the
/// carrier and passes the block's receiver, a method emitted once per union instantiation declares no type parameter and so no
/// constraint, and a value a <c>with</c> files under a union key enters the union before it is installed, so the reader's cast
/// to the key finds the union it asks for.
/// </summary>
public sealed class CarrierSpellingEmissionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "Probe.HolderExtensions.A(self)")]
    [InlineData(true, "A()")]
    public void ABareCallOfAnExtensionBlockSiblingPassesTheBlocksReceiver(bool isStatic, string expected)
    {
        var (block, receiver) = Block();
        var a = Sibling(block, "A", isStatic);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), a), [], a.ReturnType, a, []);

        Assert.Equal(expected, Rendered(call, receiver));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareCallOfAGenericSiblingWithWrittenArgumentsSuppliesTheBlocksParametersFirst()
    {
        var (block, receiver) = Block();
        var t = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(t);
        var map = Sibling(block, "Map", isStatic: false);
        map.TypeParametersList.Add(new TypeParameter("U", 0, block.Scope, null));
        var written = built.Type("String");
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), map, [written]), [], map.ReturnType, map, []);

        Assert.Equal("Probe.HolderExtensions.Map<T, string>(self)", Rendered(call, receiver));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AMethodEmittedPerUnionInstantiationDeclaresNoConstraint(bool specialized)
    {
        var program = HandBuiltModel.Class("Program");
        var method = new Method("Pick", built.Type("Void"), [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = program,
            Body = HandBuiltModel.Block(),
        };
        var t = new TypeParameter("T", 0, new Scope(program.Scope), declaringType: null) { DeclaringMethod = method };
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        method.TypeParametersList.Add(t);
        program.MethodsList.Add(method);
        var writer = new CSharpWriter();

        using(specialized ? UnionSpecialization.For(method, [built.Type("String")]) : null)
        {
            MethodEmitter.Emit(method, emitReadonly: false, writer, new DiagnosticBag());
        }

        Assert.Equal(!specialized, writer.ToString().Contains("where T : class", StringComparison.Ordinal));
        Assert.Equal(specialized, writer.ToString().Contains("Pick__", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithFilingAValueUnderAUnionKeyInstallsTheUnion(bool union)
    {
        var name = built.Type("String");
        var gauge = HandBuiltModel.Struct("Gauge");
        IMistType key = union ? new UnionType([gauge, name]) : gauge;
        var h = new LocalVariable("h", key) { IsContextBound = true };
        var value = new NewExpression(HandBuiltModel.Node(), gauge, [], constructor: null, initializer: [], parameterTypes: null);

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block(), h, key)));

        Assert.Equal(!union, emitted.Contains("var h = new Gauge()", StringComparison.Ordinal));
        Assert.Equal(union, emitted.Contains($"{TypeNameEmitter.Emit(key)} h = ", StringComparison.Ordinal));
    }

    private static (ExtensionBlock Block, LocalVariable Receiver) Block()
    {
        var holder = HandBuiltModel.Class("Holder");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = holder,
            CarrierName = "HolderExtensions",
        };

        return (block, new LocalVariable("self", holder));
    }

    private Method Sibling(ExtensionBlock block, string name, bool isStatic)
    {
        var sibling = new Method(name, built.Type("Int32"), [], new MemberModifiers { IsStatic = isStatic }) { DeclaringBlock = block };
        block.MethodsList.Add(sibling);
        return sibling;
    }

    private static string Rendered(Expression call, LocalVariable receiver)
    {
        var diagnostics = new DiagnosticBag();
        using var held = CellEmitter.Receiving(receiver, located: false, celled: false);
        var rendered = BodyEmitter.Render(call, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return rendered;
    }
}