using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class SlotCallSuspendedLocationTests
{
    [Theory]
    [InlineData("void", false)]
    [InlineData("value", true)]
    [InlineData("ref", true)]
    public void StructFieldsKeepTheirOriginalStorageWhenARoutedArgumentAwaits(string resultKind, bool nested)
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var point = HandBuiltModel.Struct("Point");
        var pair = HandBuiltModel.Struct("Pair");
        var local = Ref(new LocalVariable("location", nested ? pair : point));
        Expression whole = nested ? FieldOn(local, new Field("Point", point, default, default) { DeclaringType = pair }) : local;
        var cell = FieldOn(whole, new Field("Id", slots.Int, default, default) { DeclaringType = point });
        var slot = slots.Dependent("N");
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(array)));
        var before = new Method("Before", slots.Int, [], new MemberModifiers { IsStatic = true });
        var first = new InvocationExpression(node, new MethodReferenceExpression(node, before), [], slots.Int, before, []);
        var awaited = DropOf(pending);
        var byRef = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
        var result = resultKind == "void" ? slots.Refinements.Built.Type("Void") : slots.Int;
        var change = new Method("Change", result,
            [new Parameter("before", slots.Int), new Parameter("cell", slots.Int, byRef),
                new Parameter("whole", point, byRef), new Parameter("data", slots.ArrayOf(slot))],
            new MemberModifiers { IsStatic = true, IsRef = resultKind == "ref" });
        change.TypeParametersList.Add(slot);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, change, [length]),
            [first, cell, whole, awaited], result, change, [slots.Int, slots.Int, point, array]);

        using var routes = SlotRoutes.Enter([slot]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        if(resultKind == "ref")
        {
            BodyEmitter.EmitSequencedLocation(call, "ref int result = ref ", writer, diagnostics);
        }
        else
        {
            BodyEmitter.EmitSequenced(call, resultKind == "void" ? null : "return ", writer, diagnostics);
        }

        var emitted = writer.ToString();
        var storage = nested ? "location.Point" : "location";
        Assert.Matches(@"(?s)Before\(\).*await pending.*Change\(", emitted);
        Assert.Contains($"ref {storage}.Id, ref {storage},", emitted);
        Assert.DoesNotContain("MistIndexLocation", emitted);
    }

    [Fact]
    public void AHoistedRoutedStatementRestoresTheMemberLentThroughAnOptional()
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var unit = slots.Refinements.Built.Type("Void");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([gauge, unit]);
        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });
        var slot = slots.Dependent("N");
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(array)));
        var change = new Method("Change", unit,
            [new Parameter("target", optional, new ParameterModifier(false, false, OwnershipKind.Borrowed)),
                new Parameter("data", slots.ArrayOf(slot))],
            new MemberModifiers { IsStatic = true });
        change.TypeParametersList.Add(slot);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, change, [length]),
            [lender, DropOf(pending)], unit, change, [optional, array]);

        using var routes = SlotRoutes.Enter([slot]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, null, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"(?s)await pending.*Change\(.*MistOwnership\.Held.*;\r?\ngauge = MistOwnership\.PresentPayload", writer.ToString());
    }

    private static MemberAccessExpression FieldOn(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type,
            member: new FieldResult(field, field.DeclaringType!, []));
    }
}