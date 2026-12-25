using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ExtensionRegistryAccumulationTests
{
    [Fact]
    public void BlocksForTheSameReceiverAccumulateInDeclarationOrderWithoutMixingReceivers()
    {
        var model = new Model();
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(model, diagnostics, NullAmbientTypeProvider.Instance);
        var receiver = HandBuiltModel.Class("Holder");
        var otherReceiver = HandBuiltModel.Class("Other");
        var scope = new ReceiverScopeStub(receiver, otherReceiver);
        var unit = new CompilationUnit { SourcePath = "Extensions.mist" };
        var first = Declaration(receiver.Name, 10);
        var other = Declaration(otherReceiver.Name, 40);
        var last = Declaration(receiver.Name, 70);
        const string namespaceName = "Probe";
        context.PendingExtensions.Add(new PendingExtension(first, scope, namespaceName) { Unit = unit, Assembly = MistAssembly.Ambient });
        context.PendingExtensions.Add(new PendingExtension(other, scope, namespaceName) { Unit = unit });
        context.PendingExtensions.Add(new PendingExtension(last, scope, namespaceName) { Unit = unit });

        new ExtensionBuilder(context, context.Resolver).BuildAll();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Collection(unit.Extensions,
            block => Assert.Same(first, block.DeclarationNode),
            block => Assert.Same(other, block.DeclarationNode),
            block => Assert.Same(last, block.DeclarationNode));
        Assert.Equal([MistAssembly.Ambient, null, null], unit.Extensions.Select(block => block.Assembly));
        var registry = model.Namespaces[namespaceName].Extensions;
        Assert.Equal(2, registry.Count);
        Assert.Collection(registry[receiver],
            block => Assert.Same(unit.Extensions[0], block),
            block => Assert.Same(unit.Extensions[2], block));
        Assert.Same(unit.Extensions[1], Assert.Single(registry[otherReceiver]));
    }

    private static ExtensionBlockDeclarationNode Declaration(string receiverType, int offset)
    {
        var node = BindingFragments.At<ExtensionBlockDeclarationNode>(offset);
        node.ReceiverType = BindingFragments.TypeName(receiverType);
        node.ReceiverName = BindingFragments.Token("self");
        node.Members = [];
        return node;
    }

    private sealed class ReceiverScopeStub(ClassType receiver, ClassType otherReceiver) : Scope(null)
    {
        protected override LookupResult LookupSelf(LookupRequest request)
        {
            if(request.Name == receiver.Name)
            {
                return new TypeResult(receiver);
            }

            return request.Name == otherReceiver.Name ? new TypeResult(otherReceiver) : new NotFoundResult();
        }
    }
}