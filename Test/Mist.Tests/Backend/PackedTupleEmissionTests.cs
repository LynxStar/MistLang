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
public sealed class PackedTupleEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedTupleAssignmentsAndExchangesUseTheStoredPosition(bool exchange)
    {
        var node = HandBuiltModel.Node();
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var tuple = new NamedTupleType(new TupleType([number, number]), ["X", "Y"]);
        var field = tuple.Fields.Single(each => each.Name == "X");
        var owner = HandBuiltModel.Struct("Packet");
        var held = new Field("Held", tuple, default, default) { DeclaringType = owner, DeclarationNode = node };
        owner.FieldsList.Add(held);
        var region = new PackedRegion(node, true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(held, 0, node));
        var receiver = new LocalReferenceExpression(node, new LocalVariable("value", owner));
        var root = new MemberAccessExpression(node, receiver, held.Name, tuple, member: new FieldResult(held, owner, []));
        var target = new MemberAccessExpression(node, root, field.Name, number, member: new FieldResult(field, tuple, []));
        Expression assignment = exchange ? new ReplaceExpression(node, target, HandBuiltModel.Literal(number, 4L), number)
            : new AssignmentExpression(node, target, HandBuiltModel.Literal(number, 4L), number);

        var text = BodyEmitter.Render(assignment, new DiagnosticBag());

        Assert.Contains(exchange ? PackedEmitter.AccessSlotName(["Held", "Item1"]) : PackedEmitter.PathName(["Held", "Item1"]), text, StringComparison.Ordinal);
        Assert.DoesNotContain("_1_X", text, StringComparison.Ordinal);
    }
}