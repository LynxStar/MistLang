using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ExtensionReceiverClosingTests
{
    private readonly ExtensionFragments f = new();
    private readonly AbstractType shape = new("IShape<>", "Probe", new Scope(null), null, null);
    private readonly AbstractType sequence = new("ISequence<>", "Probe", new Scope(null), null, null);
    private readonly ClassType list = HandBuiltModel.Class("List<>");

    public ExtensionReceiverClosingTests()
    {
        shape.TypeParametersList.Add(new TypeParameter("S", 0, shape.Scope, shape));
        sequence.TypeParametersList.Add(new TypeParameter("E", 0, sequence.Scope, sequence) { ClrDeclaresOut = true });
        var element = new TypeParameter("E", 0, list.Scope, list) { ClrDeclaresOut = true };
        list.TypeParametersList.Add(element);
        list.BaseAbstractTypes.Add((MistType)Of(sequence, element));
    }

    [Theory]
    [InlineData("shapes", false, true)]
    [InlineData("shapes", true, false)]
    [InlineData("shapes-behind-a-base", false, true)]
    [InlineData("shapes-behind-a-base", true, false)]
    [InlineData("nested-shapes", false, true)]
    [InlineData("nested-shapes", true, false)]
    [InlineData("one-shape", true, true)]
    [InlineData("elements", true, true)]
    public void AStructHeldByTheReceiverIsNotHeldAsItsAbstract(string declared, bool isStruct, bool found)
    {
        MemberType held = isStruct ? HandBuiltModel.Struct("Coin") : HandBuiltModel.Class("Coin");
        held.BaseAbstractTypes.Add((MistType)Of(shape, held));
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var (taken, receiver) = declared switch
        {
            "shapes" => (Of(list, Of(shape, parameter)), Of(list, held)),
            "shapes-behind-a-base" => (Of(sequence, Of(shape, parameter)), Of(list, held)),
            "nested-shapes" => (Of(list, Of(sequence, Of(shape, parameter))), Of(list, Of(list, held))),
            "one-shape" => (Of(shape, parameter), held),
            _ => (Of(sequence, parameter), Of(list, held)),
        };
        _ = f.Method(f.Block("", taken, "Extensions", parameter), "Num");

        var result = ExtensionLookup.Find(receiver, "Num", MemberVisibility.InstanceOnly, new Scope(null), allowProperties: false, f.Binding.Built.Model);

        Assert.Equal(found, result is MethodGroupResult);
    }

    [Theory]
    [InlineData("invariant", "held", "shape", false)]
    [InlineData("invariant", "held", "open", true)]
    [InlineData("invariant", "sequence", "shapes", false)]
    [InlineData("invariant", "sequence", "elements", true)]
    [InlineData("out", "held", "shape", true)]
    [InlineData("out", "sequence", "shapes", true)]
    [InlineData("in", "held", "shape", false)]
    [InlineData("in", "consumer", "shapes-consumed", true)]
    [InlineData("invariant", "consumer", "shapes-consumed", false)]
    public void AnArgumentThatOnlyConvertsClosesOnlyASlotThatVariesItsWay(string variance, string given, string declared, bool found)
    {
        var held = HandBuiltModel.Class("Coin");
        held.BaseAbstractTypes.Add((MistType)Of(shape, held));
        var slotted = new AbstractType("ISlotted<>", "Probe", new Scope(null), null, null);
        slotted.TypeParametersList.Add(
            new TypeParameter("S", 0, slotted.Scope, slotted) { ClrDeclaresOut = variance == "out", ClrDeclaresIn = variance == "in" });
        var consumer = new AbstractType("IConsumer<>", "Probe", new Scope(null), null, null);
        consumer.TypeParametersList.Add(new TypeParameter("C", 0, consumer.Scope, consumer) { ClrDeclaresIn = true });
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var argument = given switch
        {
            "sequence" => Of(sequence, held),
            "consumer" => Of(consumer, held),
            _ => held,
        };
        var taken = declared switch
        {
            "shape" => Of(shape, parameter),
            "shapes" => Of(sequence, Of(shape, parameter)),
            "elements" => Of(sequence, parameter),
            "shapes-consumed" => Of(consumer, Of(shape, parameter)),
            _ => parameter,
        };
        _ = f.Method(f.Block("", Of(slotted, taken), "Extensions", parameter), "Num");

        var result = ExtensionLookup.Find(
            Of(slotted, argument), "Num", MemberVisibility.InstanceOnly, new Scope(null), allowProperties: false, f.Binding.Built.Model);

        Assert.Equal(found, result is MethodGroupResult);
    }

    [Theory]
    [InlineData("result", false, true)]
    [InlineData("result", true, false)]
    [InlineData("open-result", true, true)]
    [InlineData("nested-result", false, true)]
    [InlineData("nested-result", true, false)]
    [InlineData("held-in-a-sequence", false, true)]
    [InlineData("held-in-a-sequence", true, false)]
    [InlineData("parameter", false, false)]
    [InlineData("callback-parameter", false, true)]
    [InlineData("callback-parameter", true, false)]
    [InlineData("fewer-parameters", false, false)]
    [InlineData("unrelated-parameter", false, false)]
    public void AFunctionClosesTheBlockWhereItsResultAndParametersVary(string declared, bool isStruct, bool found)
    {
        MemberType held = isStruct ? HandBuiltModel.Struct("Coin") : HandBuiltModel.Class("Coin");
        held.BaseAbstractTypes.Add((MistType)Of(shape, held));
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var open = Of(shape, parameter);
        var (taken, receiver) = declared switch
        {
            "result" => (Function(open), Function(held)),
            "open-result" => (Function(parameter), Function(held)),
            "nested-result" => (Function(Function(open)), Function(Function(held))),
            "held-in-a-sequence" => (Of(sequence, Function(open)), Of(list, Function(held))),
            "parameter" => (Function(f.Int, open), Function(f.Int, held)),
            "callback-parameter" => (Function(f.Int, Function(f.Int, open)), Function(f.Int, Function(f.Int, held))),
            "fewer-parameters" => (Function(parameter), Function(held, f.Int)),
            _ => (Function(parameter, HandBuiltModel.Struct("Token")), Function(held, HandBuiltModel.Struct("Badge"))),
        };
        _ = f.Method(f.Block("", taken, "Extensions", parameter), "Num");

        var result = ExtensionLookup.Find(receiver, "Num", MemberVisibility.InstanceOnly, new Scope(null), allowProperties: false, f.Binding.Built.Model);

        Assert.Equal(found, result is MethodGroupResult);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void OnlyAMemberHandedTheReceiverNeedsItConverted(bool isStatic, bool found)
    {
        var held = HandBuiltModel.Class("Coin");
        held.BaseAbstractTypes.Add((MistType)Of(shape, held));
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        f.Block("", f.Of(f.Box, Of(shape, parameter)), "Extensions", parameter).MethodsList.Add(
            new Method("Num", f.Text, [], new MemberModifiers { IsStatic = isStatic }));

        var result = ExtensionLookup.Find(
            f.Of(f.Box, held), "Num", isStatic ? MemberVisibility.StaticOnly : MemberVisibility.InstanceOnly,
            new Scope(null), allowProperties: false, f.Binding.Built.Model);

        Assert.Equal(found, result is MethodGroupResult);
    }

    [Theory]
    [InlineData("System.Collections.Generic.List`1", true)]
    [InlineData("System.Collections.Generic.Queue`1", false)]
    public void AReceiverDeclaredTwiceForOneRuntimeTypeClosesTheBlock(string runtimeType, bool found)
    {
        list.ClrMetadataName = "System.Collections.Generic.List`1";
        var projected = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { ClrMetadataName = runtimeType };
        projected.TypeParametersList.Add(new TypeParameter("T", 0, projected.Scope, projected));
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        _ = f.Method(f.Block("", Of(list, parameter), "Extensions", parameter), "Size");

        var result = ExtensionLookup.Find(
            Of(projected, HandBuiltModel.Struct("Coin")), "Size", MemberVisibility.InstanceOnly, new Scope(null), allowProperties: false, f.Binding.Built.Model);

        Assert.Equal(found, result is MethodGroupResult);
    }

    private IMistType Function(IMistType result, params IMistType[] parameters)
    {
        return f.Binding.Built.Interner.GetOrCreateFunctionType(parameters, result);
    }

    private IMistType Of(MemberType definition, IMistType argument)
    {
        return f.Binding.Built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }
}