using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class LaterSlotCallEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnedReadonlyLoanIsEvaluatedOnceBeforeTheSlotCarrier(bool valued)
    {
        var node = HandBuiltModel.Node();
        var readonlyRef = new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);
        var generic = new TypeParameter("T", 0, new Scope(null), null);
        var identity = new Method("Identity", generic, [new Parameter("source", generic, readonlyRef)],
            new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = true });
        generic.DeclaringMethod = identity;
        identity.TypeParametersList.Add(generic);
        var nothing = slots.Refinements.Built.Type("Void");
        var optional = new UnionType([HandBuiltModel.OwnedStruct("Gauge"), nothing]);
        var input = HandBuiltRefinements.Local(optional, "input");
        var reference = new MethodReferenceExpression(node, identity, [optional]);
        var loan = new InvocationExpression(node, reference, [input], optional, identity, [optional]);
        var (call, slot) = LaterCall(loan, optional, slots.Int, readonlyRef);
        using var routes = SlotRoutes.Enter([slot]);

        var emitted = Statement(CallStatement(call, valued));

        Assert.Equal(2, emitted.Split("Identity<Gauge?>(", StringSplitOptions.None).Length);
        Assert.Contains("Use(__e2.Length, MistOptionalReadOnlyLoan<Gauge>.FromGenericLoan(__e1), __e2)", emitted);
        Assert.DoesNotContain(".ReadonlyNative", emitted);
    }
}