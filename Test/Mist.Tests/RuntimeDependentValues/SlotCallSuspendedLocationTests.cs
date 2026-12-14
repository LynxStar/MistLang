using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHoistedRoutedStatementRestoresTheMemberLentThroughAnOptional(bool indexed)
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var unit = slots.Refinements.Built.Type("Void");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var target = BorrowedOptional(slots, gauge);
        Expression lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });
        if(indexed)
        {
            var gauges = Ref(new LocalVariable("gauges", slots.Closed(slots.Array, gauge, slots.Literal(2))));
            var next = new Method("Next", slots.Int, [], new MemberModifiers { IsStatic = true });
            var index = new InvocationExpression(node, new MethodReferenceExpression(node, next), [], slots.Int, next, []);
            lender = new IndexExpression(node, gauges, index, gauge) { ParameterType = slots.Int };
        }

        var slot = slots.Dependent("N");
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(array)));
        var change = new Method("Change", unit,
            [target, new Parameter("data", slots.ArrayOf(slot))],
            new MemberModifiers { IsStatic = true });
        change.TypeParametersList.Add(slot);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, change, [length]),
            [lender, DropOf(pending)], unit, change, [target.Type, array]);

        using var routes = SlotRoutes.Enter([slot]);
        var emitted = EmitSequencedCall(call);
        if(indexed)
        {
            _ = Assert.Single(Regex.Matches(emitted, @"Next\(\)"));
            Assert.Matches(@"(?s)(?<storage>\w+) = .*\(gauges, Next\(\)\).*await pending.*Change\(.*(?<location>\k<storage>\.Array\[\k<storage>\.Index\])\)+;\s*\k<location> = MistOwnership\.PresentPayload", emitted);
        }
        else
        {
            Assert.Matches(@"(?s)await pending.*Change\(.*MistOwnership\.Held.*;\r?\ngauge = MistOwnership\.PresentPayload", emitted);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ACarrierExtensionBindsTheRoutedArgumentOnceAndRestoresTheLender(bool sibling, bool valued)
    {
        var emitted = EmitCarrierExtension(sibling, valued, routed: true);

        _ = Assert.Single(Regex.Matches(emitted, @"\bawait pending\b"));
        var binding = valued ? @"await pending.*?switch \{ var (?<data>\w+) =>" : @"(?<data>\w+) = [^\r\n]*await pending";
        Assert.Matches(@"(?s)" + binding + @".*WorkerExtensions\.Change\(.*?\(\k<data>\)\.Length, ref MistOwnership\.Held.*MistOwnership\.Filled<[^>]*>\(\k<data>,", emitted);
        if(valued)
        {
            Assert.Matches(@"MistOwnership\.Restored\(WorkerExtensions\.Change\(.*\), ref gauge, MistOwnership\.PresentPayload", emitted);
        }
        else
        {
            Assert.Matches(@"WorkerExtensions\.Change\([^\r\n]*;\r?\ngauge = MistOwnership\.PresentPayload", emitted);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrdinaryExplicitCarrierExtensionKeepsTheOptionalConversionTemporary(bool valued)
    {
        var emitted = EmitCarrierExtension(sibling: false, valued, routed: false);

        Assert.Contains("WorkerExtensions.Change(worker,", emitted);
        Assert.DoesNotContain("MistOwnership.PresentPayload", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACarrierExtensionClosedWithALiteralKeepsTheOptionalConversionTemporary(bool blockSlot)
    {
        var slots = new HandBuiltSlots();
        var node = HandBuiltModel.Node();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var target = BorrowedOptional(slots, gauge);
        var worker = HandBuiltModel.Class("Worker<>");
        _ = HandBuiltSlots.Generic(worker, "Size", slots.Int);
        var length = slots.Literal(3);
        var receiver = Ref(new LocalVariable("worker", slots.Closed(worker, length)));
        var block = new ExtensionBlock("self", "", worker.Scope, new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = receiver.Type,
            CarrierName = "WorkerExtensions",
        };
        var slot = slots.Dependent("N");
        var change = new Method("Change", slots.Int, [target, new Parameter("delta", slots.Int)], default)
        {
            DeclaringBlock = block,
            ClosedBlock = blockSlot ? block : null,
            BlockClosing = blockSlot ? TypeSubstitution.ForParameters([slot], [length]) : TypeSubstitution.Empty,
        };
        (blockSlot ? block.TypeParametersList : change.TypeParametersList).Add(slot);
        var callee = new MemberAccessExpression(node, receiver, change.Name, slots.Int, blockSlot ? [] : [length]);
        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });
        var call = new InvocationExpression(node, callee, [lender, HandBuiltModel.Literal(slots.Int, 3)], slots.Int,
            change, [target.Type, slots.Int]);

        using var routes = SlotRoutes.Enter([slot]);
        var emitted = EmitSequencedCall(call, "int result = ");

        Assert.Contains("WorkerExtensions.Change(worker,", emitted);
        Assert.DoesNotContain("MistOwnership.PresentPayload", emitted);
    }

    [Fact]
    public void ADeferredOptionalLoanFillsAndRestoresTheConvertedLender()
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var unit = slots.Refinements.Built.Type("Void");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var target = BorrowedOptional(slots, gauge);
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var payload = HandBuiltModel.Struct("Payload");
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([payload, unit]);
        var storage = new LocalVariable("storage", optional);
        var alias = new LocalVariable("alias", optional) { IsRef = true };
        var set = new Method("Set", unit, [new Parameter("value", slots.Int)], default);
        var member = new MemberAccessExpression(node, new LocalReferenceExpression(node, storage, payload), set.Name, unit);
        var update = new InvocationExpression(node, member,
            [DropOf(Ref(new LocalVariable("update", tasks.ValueTaskOf(slots.Int))))], unit, set, [slots.Int]);
        var slot = slots.Dependent("N");
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(array)));
        var change = new Method("Change", unit,
            [target, new Parameter("other", optional, new ParameterModifier(false, true, default, ByRefDirection.Ref)),
                new Parameter("data", slots.ArrayOf(slot))], new MemberModifiers { IsStatic = true });
        change.TypeParametersList.Add(slot);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, change, [length]),
            [Ref(lender), Ref(storage), DropOf(pending)], unit, change, [target.Type, optional, array]);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(storage, new VoidLiteralExpression(node, VoidReading.Absence, optional)),
            new LocalDeclarationStatement(lender, new DefaultExpression(node, gauge)),
            new ExpressionStatement(update),
            new LocalDeclarationStatement(alias, Ref(storage)),
            new ExpressionStatement(call));

        using var routes = SlotRoutes.Enter([slot]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(body, writer, diagnostics);
        var emitted = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        _ = Assert.Single(Regex.Matches(emitted, @"\bawait pending\b"));
        Assert.Matches(@"(?s)(?<data>\w+) = [^\r\n]*await pending.*Change\(\(\k<data>\)\.Length, ref MistOwnership\.Held.*data: MistOwnership\.Filled<[^>]*>\(\k<data>,.*other: ref storage\.Native\);\s*gauge = MistOwnership\.PresentPayload", emitted);
    }

    private static string EmitCarrierExtension(bool sibling, bool valued, bool routed)
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var result = valued ? slots.Int : slots.Refinements.Built.Type("Void");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var target = BorrowedOptional(slots, gauge);
        var worker = HandBuiltModel.Class("Worker");
        var block = new ExtensionBlock("self", "", worker.Scope, new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = worker,
            Receiver = new LocalVariable("self", worker),
            CarrierName = "WorkerExtensions",
        };
        var slot = slots.Dependent("N");
        IMistType length = routed ? slots.Capture(new LocalVariable("n", slots.Int)).Value : slots.ZeroOrPositive;
        var array = slots.ArrayOf(length);
        var change = new Method("Change", result, [target, new Parameter("data", routed ? slots.ArrayOf(slot) : array)], default)
        {
            DeclaringBlock = block,
        };
        if(routed)
        {
            change.TypeParametersList.Add(slot);
        }

        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });
        var receiver = Ref(new LocalVariable("worker", worker));
        IReadOnlyList<IMistType> typeArguments = routed ? [length] : [];
        Expression callee = sibling
            ? new MethodReferenceExpression(node, change, typeArguments)
            : new MemberAccessExpression(node, receiver, change.Name, result, typeArguments);
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(array)));
        var call = new InvocationExpression(node, callee, [lender, DropOf(pending)], result, change, [target.Type, array]);

        using var extension = ReceiverSpelling.EnterExtension(block);
        using var routes = SlotRoutes.Enter(change.TypeParametersList);
        return EmitSequencedCall(call, valued ? "int result = " : null);
    }

    [Fact]
    public void EachStaticDispatchArmRestoresTheMemberLentThroughAnOptional()
    {
        var slots = new HandBuiltSlots();
        var tasks = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var unit = slots.Refinements.Built.Type("Void");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var target = BorrowedOptional(slots, gauge);
        var baseType = HandBuiltModel.Struct("Base<>");
        _ = HandBuiltSlots.Generic(baseType, "N", slots.Int);
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = slots.Closed(baseType, slots.Literal(3));
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var refinements = new SlotRefinements();
        refinements.Keep(capture, IntegralSet.Everything);
        var receiver = new TypeReferenceExpression(node, slots.Closed(baseType, capture.Value));
        var change = new Method("Change", unit, [target, new Parameter("delta", slots.Int)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = baseType,
        };
        var access = new MemberAccessExpression(node, receiver, change.Name, unit);
        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });
        var pending = Ref(new LocalVariable("pending", tasks.ValueTaskOf(slots.Int)));
        var call = new InvocationExpression(node, access, [lender, DropOf(pending)], unit, change, [target.Type, slots.Int]);

        using var copy = BodyEmitter.CopyingStatics(derived, baseType);
        using var routes = SlotRoutes.Enter(baseType.TypeParametersList);
        using var predicates = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);
        var emitted = EmitSequencedCall(call);
        Assert.Contains("else", emitted);
        Assert.Equal(2, Regex.Matches(emitted, @"\.Change\([^\r\n]*\bawait pending[^\r\n]*;\r?\n\s*gauge = MistOwnership\.PresentPayload").Count);
    }

    private static Parameter BorrowedOptional(HandBuiltSlots slots, IMistType gauge)
    {
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([gauge, slots.Refinements.Built.Type("Void")]);
        return new Parameter("target", optional, new ParameterModifier(false, false, OwnershipKind.Borrowed));
    }

    private static string EmitSequencedCall(InvocationExpression call, string? lead = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, lead, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static MemberAccessExpression FieldOn(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type,
            member: new FieldResult(field, field.DeclaringType!, []));
    }
}