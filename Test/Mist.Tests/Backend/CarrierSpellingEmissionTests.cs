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
/// Calls and installs whose C# spelling differs from Mist's: a bare call of an extension block's sibling names the carrier,
/// passing an instance sibling the block's receiver and a static one the block's type parameters, a method emitted once per union instantiation declares no type parameter and so no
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "Probe.HolderExtensions.A<T>()")]
    [InlineData(false, "A()")]
    public void ABareCallOfAStaticSiblingSpellsTheBlocksTypeParametersCSharpCannotInfer(bool generic, string expected)
    {
        var (block, receiver) = Block();
        if(generic)
        {
            block.TypeParametersList.Add(new TypeParameter("T", 0, block.Scope, null));
        }

        var a = Sibling(block, "A", isStatic: true);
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
    [Trait("Tier", "2")]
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
    [InlineData("union", true)]
    [InlineData("optional, from a member", true)]
    [InlineData("optional, from void", true)]
    [InlineData("the member's own type", false)]
    public void AWithFilingAValueUnderAUnionKeyInstallsTheUnion(string key, bool entered)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        IMistType filed = key switch
        {
            "union" => new UnionType([gauge, built.Type("String")]),
            "the member's own type" => gauge,
            _ => new UnionType([gauge, built.Type("Void")]),
        };
        var h = new LocalVariable("h", filed) { IsContextBound = true };
        Expression value = key == "optional, from void" ? new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, filed)
            : new NewExpression(HandBuiltModel.Node(), gauge, [], constructor: null, initializer: [], parameterTypes: null);

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block(), h, filed)));

        Assert.Equal(!entered, emitted.Contains("var h = new Gauge()", StringComparison.Ordinal));
        Assert.Equal(entered, emitted.Contains($"{TypeNameEmitter.Emit(filed)} h = ", StringComparison.Ordinal));
        Assert.Contains($"MistContext.Push<{TypeNameEmitter.EmitContextKey(filed)}>(h);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionKeyedWithReleasesTheLinearMemberItInstalledOnce()
    {
        var f = new LifetimeFragments();
        var grip = HandBuiltModel.Struct("Grip");
        grip.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        grip.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = grip });
        IMistType filed = new UnionType([grip, built.Type("String")]);
        var h = new LocalVariable("h", filed) { IsContextBound = true };
        var value = new NewExpression(HandBuiltModel.Node(), grip, [], constructor: null, initializer: [], parameterTypes: null);

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(new WithBlockStatement(value, HandBuiltModel.Block(), h, filed)));

        Assert.Contains($"{TypeNameEmitter.Emit(filed)} h = ", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split(".Drop()").Length - 1);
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