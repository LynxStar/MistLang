using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotLiftResidualDecisionTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AParameterizedSlot_IsSkippedNotLifted_SoAPlainSlotAfterItStillLiftsAndItsFillerIsPassed()
    {
        var transform = new AbstractType("ITransform<>", "Probe", new Scope(null), null, null);
        transform.TypeParametersList.Add(new TypeParameter("TIn", 0, transform.Scope, transform));
        transform.TypeParametersList.Add(new TypeParameter("TOut", 1, transform.Scope, transform));
        var converter = new AbstractType("IConverter<>", "Probe", new Scope(null), null, null);
        var input = new TypeParameter("TIn", 0, converter.Scope, converter);
        converter.TypeParametersList.Add(input);
        var converted = new TypeSlot("Converted<>", 0, converter.Scope, converter);
        var output = new TypeParameter("TOut", 0, converter.Scope, converted);
        converted.TypeParametersList.Add(output);
        converted.ConstraintsList.Add(new TypeConstraint(new ConstructedType(transform, [input, output])));
        converter.TypeSlotsList.Add(converted);
        var element = new TypeSlot("Element", 1, converter.Scope, converter);
        converter.TypeSlotsList.Add(element);

        var conformer = HandBuiltModel.Class("IntConverter");
        var nested = new ClassType("Converted<>", "Probe", new Scope(conformer.Scope), conformer, null);
        nested.TypeParametersList.Add(new TypeParameter("TOut", 0, nested.Scope, nested));
        conformer.NestedTypes.Add(nested);
        conformer.NestedTypes.Add(new TypeAlias("Element", "Probe", new Scope(null), conformer, null!) { AliasedType = built.Type("String") });

        Assert.Same(element, Assert.Single(SlotLift.Lifted(converter)));
        Assert.Equal(
            "global::Probe.IConverter<int, string>",
            TypeNameEmitter.Emit(SlotLift.Base(new ConstructedType(converter, [built.Type("Int32")]), conformer)!));
    }
}