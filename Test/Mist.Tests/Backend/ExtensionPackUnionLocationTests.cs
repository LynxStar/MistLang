using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ExtensionPackUnionLocationTests
{
    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 25)]
    public void AnUnspellableUnionIsRefusedAtItsPacksDeclaration(bool methodOwnsPack, int expectedOffset)
    {
        var built = new HandBuiltModel();
        var block = new ExtensionBlock("self", "Probe", new Scope(null), DeclarationFragments.At<ExtensionBlockDeclarationNode>(10))
        {
            ResolvedReceiverType = HandBuiltModel.Class("Holder"),
        };
        var pack = new TypeParameter("Ts", 0, block.Scope, null) { PackKind = TypePackKind.Unbracketed, PackLength = 2 };
        var union = built.Interner.GetOrCreateUnionType([built.Type("Void"), pack.ElementAt(0)]);
        var method = new Method("Use", built.Type("Int32"), [new Parameter("maybe", union)], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(25),
        };
        if(methodOwnsPack)
        {
            pack.DeclaringMethod = method;
            method.TypeParametersList.Add(pack);
        }
        else
        {
            block.TypeParametersList.Add(pack);
        }

        block.MethodsList.Add(method);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Extensions.Add(block);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0026", refusal.Number.Value);
        var location = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("hand-built.mist", expectedOffset, 1), (location.Path, location.Offset, location.Length));
    }
}