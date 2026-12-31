using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CompositeApplicationRecordingTests
{
    private readonly ProgramModelClass programModel = new();
    private readonly ClassType widget = new("Widget", "Probe", new Scope(null), null, null);
    private readonly ClassType gadget = new("Gadget", "Probe", new Scope(null), null, null);
    private readonly ScopeResolver resolver;
    private readonly FileScope scope;

    public CompositeApplicationRecordingTests()
    {
        var diagnostics = new DiagnosticBag();
        _ = programModel.AddSelfAssembly("Test");
        var context = new BuilderContext(programModel, diagnostics, NullAmbientTypeProvider.Instance);
        _ = programModel.GetOrAddNamespace("Probe");
        _ = programModel.RegisterType(widget);
        _ = programModel.RegisterType(gadget);
        scope = new FileScope(context.ScopeFor(programModel.SelfAssembly!), programModel, diagnostics);
        scope.DeclareImport("Probe");
        resolver = new ScopeResolver(context);
    }

    [Fact]
    public void AWrittenUnionIsRecordedOnceWithItsConstituents()
    {
        var union = ParsedSyntax.Parse("Widget | Gadget", MistParser.WithPositions.ParseTypeReference);

        _ = resolver.Resolve(union, scope);

        AssertRecorded(CompositeKind.Union, union, widget, gadget);
    }

    [Fact]
    public void AWrittenTupleIsRecordedOnceWithItsElements()
    {
        var reference = ParsedSyntax.Parse("(Widget, Gadget)", MistParser.WithPositions.ParseTypeReference);
        var tuple = reference.First;

        _ = resolver.Resolve(reference, scope);

        AssertRecorded(CompositeKind.Tuple, tuple, widget, gadget);
    }

    [Fact]
    public void AWrittenArrayIsRecordedWithItsElementType()
    {
        var reference = ParsedSyntax.Parse("Widget[]", MistParser.WithPositions.ParseTypeReference);
        var array = reference.First;

        _ = resolver.Resolve(reference, scope);

        AssertRecorded(CompositeKind.Array, array, widget);
    }

    [Fact]
    public void AWrittenFunctionTypeIsRecordedWithItsResultLast()
    {
        var reference = ParsedSyntax.Parse("func<Widget, Gadget>", MistParser.WithPositions.ParseTypeReference);
        var function = reference.First;

        _ = resolver.Resolve(reference, scope);

        AssertRecorded(CompositeKind.Function, function, widget, gadget);
    }

    [Fact]
    public void ANamedFuncIsRecordedAsTheFunctionTypeItIsWithItsResultLast()
    {
        var func = new ClassType("Func<,>", "Standard", new Scope(null), null, null);
        func.TypeParametersList.Add(new TypeParameter("TArgs", 0, func.Scope, func) { PackKind = TypePackKind.Unbracketed });
        func.TypeParametersList.Add(new TypeParameter("TResult", 1, func.Scope, func));
        _ = programModel.RegisterType(func);
        scope.DeclareImport("Standard");
        var reference = ParsedSyntax.Parse("Func<Widget, Gadget>", MistParser.WithPositions.ParseTypeReference);
        var named = reference.First;

        _ = resolver.Resolve(reference, scope);

        AssertRecorded(CompositeKind.Function, named, widget, gadget);
    }

    [Fact]
    public void ANamedTypeRecordsNoComposite()
    {
        _ = resolver.Resolve(ParsedSyntax.Parse("Widget", MistParser.WithPositions.ParseTypeReference), scope);

        Assert.Empty(programModel.CompositeApplications.Applications);
    }

    private void AssertRecorded(CompositeKind kind, Storm.Runtime.SyntaxNode node, params MistType[] parts)
    {
        var application = Assert.Single(programModel.CompositeApplications.Applications);
        Assert.Equal(kind, application.Kind);
        Assert.Same(node, application.Node);
        Assert.Equal(parts, application.Parts);
    }
}