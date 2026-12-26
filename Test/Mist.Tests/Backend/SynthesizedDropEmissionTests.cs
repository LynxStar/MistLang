using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SynthesizedDropEmissionTests
{
    private readonly LifetimeFragments fragments = new();

    [Fact]
    public void EveryLaterFieldIsReleasedInItsOwnFinally()
    {
        var owner = fragments.Holder;
        _ = AddField(owner, "Third", fragments.Token);

        var emitted = Emit(owner);

        Assert.Matches(
            @"try\s*\{\s*try\s*\{\s*this\.First\.Drop\(\);\s*\}\s*finally\s*\{\s*this\.Second\.Drop\(\);\s*\}\s*\}\s*finally\s*\{\s*this\.Third\.Drop\(\);\s*\}",
            emitted);
    }

    [Fact]
    public void ATrackedStructTestsTheLaterFieldsStateInsideItsFinally()
    {
        var owner = fragments.RelevantStruct("Owner");
        owner.MethodsList.Clear();
        var slot = fragments.RelevantStruct("Slot");
        var first = AddField(owner, "First", slot);
        var second = AddField(owner, "Second", slot);

        var emitted = Emit(owner);

        Assert.Matches(@"try\s*\{\s*if \([^\r\n]*\.First""\)\).*this\.First\.Drop\(\);", emitted);
        Assert.Matches(@"finally\s*\{\s*if \([^\r\n]*\.Second""\)\).*this\.Second\.Drop\(\);", emitted);
        Assert.Contains(ConstructionLowering.FieldKey(first), emitted, StringComparison.Ordinal);
        Assert.Contains(ConstructionLowering.FieldKey(second), emitted, StringComparison.Ordinal);
    }

    private static Field AddField(ConcreteType owner, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static string Emit(ConcreteType type)
    {
        using var construction = ConstructionLowering.Enter();
        var writer = new CSharpWriter();
        var anyEmitted = false;
        DropEmitter.Emit(type, writer, ref anyEmitted);
        return writer.ToString();
    }
}