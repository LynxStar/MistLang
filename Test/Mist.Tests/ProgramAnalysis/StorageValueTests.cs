using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class StorageValueTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalHoleFormatsOnlyThePresentPayload()
    {
        var type = Class("Box");
        var optional = new UnionType([type, new ClassType("Void", "Standard", null, null, null)]);
        var hole = Literal(optional);
        var content = new FlowContent(CloneDerivation.Empty, TypeSubstitution.Empty);

        var choice = Assert.IsType<GuardedValue>(content.Formatting(hole));

        Assert.Same(hole, choice.Guard);
        Assert.Equal(GuardResult.Format, choice.Positive);
        Assert.Equal(GuardResult.AbsentText, choice.Negative);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConversionCopiesPrivateStateThroughTheConstructedBase()
    {
        var parent = Class("Parent<>");
        var parameter = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(parameter);
        var state = new Field("state", parameter, default, new MemberModifiers { Accessibility = Accessibility.Private, IsReadonly = true });
        parent.FieldsList.Add(state);
        var text = Class("Text");
        var source = Class("Source", new ConstructedType(parent, [text]));
        var copy = Class("Copy");
        var target = new Field("state", text, default, state.Modifiers);
        copy.FieldsList.Add(target);

        var pair = Assert.Single(CloneConversions.Fields(source, copy)!);

        Assert.Same(state, pair.From);
        Assert.Same(target, pair.To);
        Assert.Same(text, pair.Type);
        Assert.Same(text, pair.Destination);
    }
}