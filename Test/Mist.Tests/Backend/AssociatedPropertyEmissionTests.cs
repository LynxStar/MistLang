using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AssociatedPropertyEmissionTests
{
    [Fact]
    public void AnErasedPropertyReadRestoresTheLiftedSlot()
    {
        var (access, _) = PropertyAccess();

        Assert.Equal("((__associated_0_0)(boxer.Value))", Emit(access));
    }

    [Fact]
    public void AnErasedPropertyWriteUsesTheSetter()
    {
        var (access, projected) = PropertyAccess();
        var node = HandBuiltModel.Node();
        var value = new LocalReferenceExpression(node, new LocalVariable("item", projected));
        var assignment = new AssignmentExpression(node, access, value, projected);

        Assert.Equal("boxer.Value = item", Emit(assignment));
    }

    private static (MemberAccessExpression Access, AssociatedType Projected) PropertyAccess()
    {
        var built = new HandBuiltModel();
        var contract = new AbstractType("IBoxer", "Probe", new Scope(null), null, null);
        var bound = new AbstractType("IValue", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Held<>", 0, contract.Scope, contract);
        slot.TypeParametersList.Add(new TypeParameter("V", 0, contract.Scope, slot));
        slot.ConstraintsList.Add(new TypeConstraint(bound));
        contract.TypeSlotsList.Add(slot);
        var argument = built.Type("Int32");
        var property = new Property("Value", new ConstructedType(slot, [argument]), default)
        {
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
            DeclaringType = contract,
        };
        var receiver = new TypeParameter("T", 0, contract.Scope, null);
        receiver.ConstraintsList.Add(new TypeConstraint(contract));
        var projected = new AssociatedType(receiver, slot, contract, [argument]);
        var method = new Method("Use", new TupleType([projected]), [], default);
        method.TypeParametersList.Add(receiver);
        receiver.DeclaringMethod = method;

        var node = HandBuiltModel.Node();
        var boxer = new LocalReferenceExpression(node, new LocalVariable("boxer", receiver));
        return (new MemberAccessExpression(node, boxer, "Value", projected, member: new PropertyResult(property, contract, [])), projected);
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.Empty(diagnostics.Admitted);
        return writer.ToString();
    }
}