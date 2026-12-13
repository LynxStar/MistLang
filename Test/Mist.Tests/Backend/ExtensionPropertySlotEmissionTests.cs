using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ExtensionPropertySlotEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly TypeParameter n;
    private readonly ExtensionBlock block;
    private readonly Property size;

    public ExtensionPropertySlotEmissionTests()
    {
        box = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        box.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(box);
        n = slots.Dependent("N");
        block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "BoxExtensions",
            ResolvedReceiverType = slots.Closed(box, n),
        };
        block.TypeParametersList.Add(n);
        size = new Property("Size", slots.Int, default)
        {
            DeclaringBlock = block,
            Getter = new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(slots.Int, 1L) },
        };
        block.PropertiesList.Add(size);
    }

    [Fact]
    public void AValueRoutedBlockSlotIsAHiddenParameterOfTheGetterThatEveryReadPassesFromItsClosing()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var pick = new Method("Pick", slots.Closed(box, capture.Value), [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null) };
        var picked = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), pick, []), [], pick.ReturnType, pick, []);
        using var routes = SlotRoutes.Enter([n, box.TypeParametersList[0]]);

        Assert.Contains("public static int get_Size(this global::Probe.Box self, int __N)", Declared(), StringComparison.Ordinal);
        Assert.Equal("global::Probe.BoxExtensions.get_Size(b, b.__N)", Emit(Read(HandBuiltRefinements.Local(slots.Closed(box, capture.Value), "b"), capture.Value)));
        Assert.Equal("global::Probe.BoxExtensions.get_Size(c, 5)", Emit(Read(HandBuiltRefinements.Local(slots.Closed(box, slots.Literal(5)), "c"), slots.Literal(5))));
        Assert.Equal("(Pick() switch { var __e1 => global::Probe.BoxExtensions.get_Size(__e1, __e1.__N) })", Emit(Read(picked, capture.Value)));
    }

    [Fact]
    public void ACarrierRoutedBlockSlotIsAConstrainedTypeParameterOfTheGetterThatEveryReadNames()
    {
        using var routes = SlotRoutes.Enter([]);

        var declared = Declared();
        var read = Emit(Read(HandBuiltRefinements.Local(slots.Closed(box, slots.Literal(5)), "c"), slots.Literal(5)));

        Assert.Contains("public static int get_Size<TN>(this global::Probe.Box<TN> self)", declared, StringComparison.Ordinal);
        Assert.Contains("where TN : ", declared, StringComparison.Ordinal);
        Assert.StartsWith("global::Probe.BoxExtensions.get_Size<", read, StringComparison.Ordinal);
        Assert.EndsWith(">(c)", read, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadOfABlockTheReceiverDoesNotCloseKeepsTheGetterCalledWithTheReceiverAlone()
    {
        using var routes = SlotRoutes.Enter([]);
        var access = new ExtensionPropertyAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(box, slots.Literal(5)), "c"), size, block.CarrierName, slots.Int)
        {
            Block = block,
        };

        Assert.Null(ExtensionPropertyCalls.Getter(access));
        Assert.Equal("global::Probe.BoxExtensions.get_Size(c)", Emit(access));
    }

    private ExtensionPropertyAccessExpression Read(Expression receiver, IMistType argument)
    {
        return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, size, block.CarrierName, slots.Int)
        {
            Block = block,
            BlockClosing = TypeSubstitution.ForParameters(block.TypeParametersList, [argument]),
        };
    }

    private string Declared()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join(" | ", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return writer.ToString();
    }
}