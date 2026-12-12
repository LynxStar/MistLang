using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class QualifiedMemberModifierTests
{
    public static TheoryData<ModifierNode, string> Refused => new()
    {
        { new PublicModifierModifierNode(), "public" },
        { new PrivateModifierModifierNode(), "private" },
        { new ProtectedModifierModifierNode(), "protected" },
        { new InternalModifierModifierNode(), "internal" },
        { new StaticModifierModifierNode(), "static" },
        { new SealedModifierModifierNode(), "sealed" },
        { new IntrinsicModifierModifierNode(), "intrinsic" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void AModifierAQualifiedMemberCannotCarry_IsRefusedAndCleared(ModifierNode modifier, string spelled)
    {
        var diagnostics = new DiagnosticBag();
        var written = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsSealed = true, IsIntrinsic = true };

        var admitted = QualifiedMembers.Admit([modifier], written, "Size", HandBuiltModel.Node(12), diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0636", diagnostic.Number.Value);
        Assert.Equal<SlotValue>([new EnumValue(spelled), new NameValue("Size")], diagnostic.Arguments);
        Assert.Equal(Accessibility.Private, admitted.Accessibility);
        Assert.False(admitted.IsStatic || admitted.IsSealed || admitted.IsIntrinsic);
    }

    [Fact]
    public void EachRefusedModifierIsOneDiagnostic()
    {
        var diagnostics = new DiagnosticBag();

        _ = QualifiedMembers.Admit([new PublicModifierModifierNode(), new StaticModifierModifierNode()], default, "Size", HandBuiltModel.Node(12), diagnostics);

        Assert.Equal(["public", "static"], diagnostics.ToImmutableArray().Select(each => ((EnumValue)each.Arguments[0]).Token));
    }

    [Fact]
    public void TheModifiersAMethodMayCarryKeepTheirMeaning()
    {
        var diagnostics = new DiagnosticBag();
        var written = new MemberModifiers { IsAsync = true, IsPure = true, IsReadonly = true, IsLocal = true, IsRef = true };
        ImmutableArray<ModifierNode> nodes = [new AsyncModifierModifierNode(), new PureModifierModifierNode(), new ReadonlyModifierModifierNode(), new LocalModifierModifierNode(), new RefModifierModifierNode()];

        var admitted = QualifiedMembers.Admit(nodes, written, "Size", HandBuiltModel.Node(12), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(written with { Accessibility = Accessibility.Private }, admitted);
    }

    [Fact]
    public void AMemberWithNoModifiers_IsPrivateToTheModel()
    {
        var diagnostics = new DiagnosticBag();

        var admitted = QualifiedMembers.Admit(default, default, "Size", HandBuiltModel.Node(12), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(Accessibility.Private, admitted.Accessibility);
    }
}