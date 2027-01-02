using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OverloadFailureSnapshotTests
{
    [Theory]
    [InlineData(false, "MIST0391")]
    [InlineData(true, "MIST0392")]
    public void InferenceSnapshotsKeepTypedSlotsDeclaredOrderAndFrameEvidence(bool conflict, string number)
    {
        var built = new HandBuiltModel();
        var first = new TypeParameter("T", 0, new Scope(null), null);
        var second = new TypeParameter("U", 1, new Scope(null), null);
        var method = new Method("Run", built.Type("Void"), [], DeclarationFragments.Public);
        method.TypeParametersList.AddRange([first, second]);
        var choice = new OverloadChoice<Method>
        {
            Selected = null,
            Uninferred = [method],
            UninferredConflict = conflict ? new TypeArgumentConflict(first, [built.Type("Int32"), built.Type("String")]) : null,
        };
        var node = HandBuiltModel.Node(11);
        ImmutableArray<Frame> frames = [new WithholdingFrame(new SymbolValue("Hidden", "Hidden"), new EnumValue("pointer"))];
        var diagnostics = new DiagnosticBag();

        OverloadFailure.Report(choice, [method], [], "method 'Run'", node, diagnostics, frames);

        var occurrence = Assert.Single(diagnostics.Admitted);
        Assert.Equal(number, occurrence.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, occurrence.Location);
        Assert.Same(frames[0], Assert.Single(occurrence.Frames));
        var declared = Assert.IsType<SequenceValue>(occurrence.Arguments[conflict ? 3 : 1]);
        Assert.Equal(SlotKind.Type, declared.ElementKind);
        Assert.Equal(["T", "U"], declared.Items.Select(item => Assert.IsType<TypeValue>(item).Spelling));
        Assert.Equal("'", declared.ItemPrefix);
        Assert.Equal("'", declared.ItemSuffix);
        if(conflict)
        {
            Assert.Equal("T", Assert.IsType<TypeValue>(occurrence.Arguments[1]).Spelling);
            var bounds = Assert.IsType<SequenceValue>(occurrence.Arguments[2]);
            Assert.Equal(["int", "string"], bounds.Items.Select(item => Assert.IsType<TypeValue>(item).Spelling));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumRefusalKeepsItsOwnAnchorOrUsesTheCallAnchor(bool own)
    {
        var built = new HandBuiltModel();
        var call = HandBuiltModel.Node(11);
        var source = HandBuiltModel.Node(23);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var diagnostics = new DiagnosticBag();
        var choice = new OverloadChoice<Method>
        {
            Selected = null,
            RefusedEnum = new EnumBoundRefusal(built.Type("Int32"), built.Type("String"), parameter, "it is computed", own ? source : null),
        };

        OverloadFailure.Report(choice, [], [], "method 'Run'", call, diagnostics);

        var occurrence = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0178", occurrence.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(own ? source : call).Location, occurrence.Location);
        _ = Assert.IsType<TypeValue>(occurrence.Arguments[0]);
        _ = Assert.IsType<OptionalValue>(occurrence.Arguments[1]);
        Assert.Equal("T", Assert.IsType<NameValue>(occurrence.Arguments[3]).Name);
        Assert.EndsWith("because it is computed.", occurrence.Message, StringComparison.Ordinal);
    }
}