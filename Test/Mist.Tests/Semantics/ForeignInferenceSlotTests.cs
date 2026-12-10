using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ForeignInferenceSlotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenReceiverParameterDoesNotContributeToTheMethodSlot(bool sameName)
    {
        var built = new HandBuiltModel();
        var method = MethodWithOpenReceiver();
        var ownerParameter = method.DeclaringType!.TypeParametersList[0];
        var receiver = TypeSubstitution.Empty;
        if(sameName)
        {
            var other = HandBuiltModel.Class("Caller<>");
            var foreign = new TypeParameter("T", 0, other.Scope, other);
            other.TypeParametersList.Add(foreign);
            receiver = TypeSubstitution.ForParameters([ownerParameter], [foreign]);
        }

        var expected = built.Type("Int32");
        var inferred = TypeArgumentInference.Infer(method,
            [HandBuiltModel.Literal(built.Type("String")), HandBuiltModel.Literal(expected)],
            receiver, built.Interner, null, out var conflict);

        Assert.Null(conflict);
        Assert.Same(expected, Assert.Single(inferred));
    }

    [Fact]
    public void ReceiverEvidenceAloneLeavesTheMethodSlotUnbound()
    {
        var built = new HandBuiltModel();
        var method = MethodWithOpenReceiver();
        method.ParametersList.RemoveAt(1);

        var inferred = TypeArgumentInference.Infer(method, [HandBuiltModel.Literal(built.Type("String"))],
            TypeSubstitution.Empty, built.Interner, null, out var conflict);

        Assert.Null(conflict);
        Assert.Null(Assert.Single(inferred));
    }

    private static Method MethodWithOpenReceiver()
    {
        var owner = HandBuiltModel.Class("Container<>");
        var outer = new TypeParameter("TContainer", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(outer);
        var scope = new MethodScope(owner.Scope);
        var local = new TypeParameter("T", 0, scope, owner);
        var method = new Method("Choose", local, [new Parameter("outer", outer), new Parameter("value", local)], default)
        {
            Scope = scope,
            DeclaringType = owner,
        };
        local.DeclaringMethod = method;
        method.TypeParametersList.Add(local);
        owner.MethodsList.Add(method);
        return method;
    }
}