using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedForwarderRouteTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyANestedStructLosesItsAnchorThroughAnInheritedFieldForwarder(bool nested)
    {
        var slots = new HandBuiltSlots();
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "T", slots.Int);
        var root = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Root<>"), "K", slots.Int);
        var middle = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Middle<>"), "M", slots.Int);
        var derived = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Derived<>"), "N", slots.Int);
        var throughMiddle = slots.Closed(middle, derived.TypeParametersList[0]);
        var throughRoot = slots.Closed(root, middle.TypeParametersList[0]);
        middle.BaseType = throughRoot;
        derived.BaseType = throughMiddle;

        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var declared = slots.Closed(tag, root.TypeParametersList[0]);
        var read = slots.Closed(tag, UnknownType.Instance);
        var field = new Field("Items", nested ? slots.Closed(list, declared) : declared, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = root,
        };
        root.FieldsList.Add(field);
        var receiver = HandBuiltRefinements.Local(slots.Closed(derived, UnknownType.Instance), "value");
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, nested ? slots.Closed(list, read) : read,
            member: new FieldResult(field, root, [throughMiddle, throughRoot]));
        var built = slots.Refinements.Built;
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", built.Type("Void"), [], default)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(access)),
            },
        });

        var slot = tag.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([slot]);
        Assert.True(SlotRoutes.IsAnchored(slot));

        using var bases = SlotBases.Enter(built.Model);

        Assert.Same(field, Assert.Single(SlotBases.Forwards(derived)).Member);
        Assert.Equal(!nested, SlotRoutes.IsAnchored(slot));
    }
}