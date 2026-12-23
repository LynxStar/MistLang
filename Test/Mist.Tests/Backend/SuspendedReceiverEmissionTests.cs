using System.Collections;
using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SuspendedReceiverEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly IMistType ticket = LendingConventionTests.Type("linear struct");
    private StructType? unit;

    [Theory]
    [InlineData(false, "return MistOwnership.Lent(ref held, new Ticket(), ref owed).Add(1);")]
    [InlineData(true, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nreturn held.Add(__e1);")]
    public void AHeldTemporaryIsReachedInItsStorageAfterTheArgumentAwaits(bool awaits, string expected)
    {
        Assert.Equal(expected, EmitHeld(receiver => Add(receiver, awaits)));
    }

    [Fact]
    public void ACallNestedInAnotherRunsAheadWithoutALocalFunction()
    {
        var emitted = EmitHeld(receiver => new BinaryExpression(HandBuiltModel.Node(), f.Call(f.Risky), BinaryOperatorKind.Add, Add(receiver, awaits: true), f.Int32));

        Assert.Equal("int __e1 = Sink.Risky();\n_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e2 = await pending;\nreturn __e1 + held.Add(__e2);", emitted);
    }

    [Fact]
    public void AnInitializerEntryTakesItsReceiverAfterTheConstruction()
    {
        var emitted = EmitHeld(receiver => new NewExpression(HandBuiltModel.Node(), f.Box, [], null,
            [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", Add(receiver, awaits: true), f.Int32)], []));

        Assert.Matches(@"(?s)^Box (\w+) = new Box\(\);.*held = new Ticket\(\).*await pending;.*\1\.Count = held\.Add\(\w+\);.*return \1;$", emitted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ASelectionBetweenLocalsIsMadeBeforeTheAwaitAndReachedAfterIt(bool coalesced, bool ordinary)
    {
        var node = HandBuiltModel.Node();
        var type = ordinary ? HandBuiltModel.Struct("Pair") : ticket;
        var second = Ref(f.Local("b", type));
        Expression selection = coalesced
            ? new CoalesceExpression(node, Ref(f.Local("a", f.Optional(type))), second, type)
            : new SwitchExpression(node, f.Condition(),
            [
                new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, Ref(f.Local("a", type))),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, second),
            ], type);

        var emitted = Emit(Add(selection, awaits: true));

        Assert.Matches(@"(?s)^int (\w+) = 0;.*\1 = 1;.*int (\w+) = await pending;\s*return \(\(\1 == 0 \? ref .*\ba\b.* : ref b\)\)\.Add\(\2\);$", emitted);
    }

    [Fact]
    public void AnOrdinaryStructAnArmBindsIsCopiedBeforeTheAwait()
    {
        var node = HandBuiltModel.Node();
        var pair = HandBuiltModel.Struct("Pair");
        var bound = f.Local("bound", pair);
        var selection = new SwitchExpression(node, Ref(f.Local("a", pair)),
        [
            new SwitchArm(node, new CatchAllPattern(node, pair, bound), f.Condition(), Ref(bound)),
            new SwitchArm(node, new CatchAllPattern(node, pair, null), null, Ref(f.Local("b", pair))),
        ], pair);

        var emitted = Emit(Add(selection, awaits: true));

        Assert.Matches(@"(?s)\b(\w+) = bound;.*await pending;\s*return \(\(\w+ == 0 \? ref \1 : ref b\)\)\.Add\(\w+\);$", emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReturnedReferenceASelectionChoosesIsNotReachedAfterTheAwait(bool awaits)
    {
        var node = HandBuiltModel.Node();
        var pair = HandBuiltModel.Struct("Pair");
        var slot = new Method("Slot", pair, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        var returned = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, pair), [], pair, slot, []);
        var selection = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, returned),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(f.Local("b", pair))),
        ], pair);
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitSequenced(Add(selection, awaits), null, new CSharpWriter(), diagnostics);

        var findings = diagnostics.ToImmutableArray();
        Assert.Equal(awaits ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [InlineData("call", "struct", true, true)]
    [InlineData("call on a field", "struct", true, true)]
    [InlineData("index", "struct", true, true)]
    [InlineData("setter", "struct", true, true)]
    [InlineData("compound setter", "struct", true, true)]
    [InlineData("indexer setter", "struct", true, true)]
    [InlineData("call", "struct", false, false)]
    [InlineData("setter", "struct", false, false)]
    [InlineData("call", "type parameter", true, true)]
    [InlineData("call", "readonly struct", true, false)]
    [InlineData("call", "class", true, false)]
    [InlineData("setter", "class", true, false)]
    [InlineData("call on a field", "class", true, false)]
    [InlineData("extension call", "struct", true, false)]
    public void AMemberOfAReturnedStructIsNotReachedAfterAnAwait(string form, string kind, bool awaits, bool refused)
    {
        var node = HandBuiltModel.Node();
        var pair = HandBuiltModel.Struct("Pair");
        MemberType holder = kind == "class" ? HandBuiltModel.Class("Pair") : pair;
        pair.Modifiers = new MemberModifiers { IsReadonly = kind == "readonly struct" };
        IMistType held = kind == "type parameter" ? new TypeParameter("T", 0, new Scope(null), null) : holder;
        var inner = form == "call on a field" ? HandBuiltModel.Struct("Inner") : holder;
        var slot = new Method("Slot", held, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        Expression returned = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, held), [], held, slot, []);
        var receiver = ReferenceEquals(inner, holder) ? returned
            : new MemberAccessExpression(node, returned, "Part", inner, member: new FieldResult(new Field("Part", inner, default, default) { DeclaringType = holder }, holder, []));
        Expression value = awaits ? Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 7L);
        var add = new Method("Add", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = inner };
        if(form == "extension call")
        {
            add = new Method("Add", f.Int32, [new Parameter("n", f.Int32)], default)
            {
                DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = inner },
            };
        }

        var accessor = new PropertyAccessor { IsAuto = true };
        var count = new Property("Count", f.Int32, default) { DeclaringType = inner, Getter = accessor, Setter = accessor };
        var property = new MemberAccessExpression(node, receiver, count.Name, f.Int32, member: new PropertyResult(count, inner, []));
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = inner, Getter = accessor, Setter = accessor };
        Expression use = form switch
        {
            "index" => new IndexExpression(node, receiver, value, f.Int32) { Indexer = indexer },
            "setter" => new AssignmentExpression(node, property, value, f.Int32),
            "compound setter" => new CompoundAssignmentExpression(node, property, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None),
            "indexer setter" => new AssignmentExpression(node, new IndexExpression(node, receiver, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = indexer }, value, f.Int32),
            _ => new InvocationExpression(node, new MemberAccessExpression(node, receiver, add.Name, f.Int32), [value], f.Int32, add, [f.Int32]),
        };
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(use, null, new CSharpWriter(), diagnostics);

        var findings = diagnostics.ToImmutableArray();
        Assert.Equal(refused ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [InlineData("assigned", "return box.Slot(held.Add(__e1)) = 7;")]
    [InlineData("compounded", "return box.Slot(held.Add(__e1)) += 7;")]
    [InlineData("assigned at an element", "return box.Slot(held.Inner[__e1]) = 7;")]
    [InlineData("assigned after a hoisted value", "ref int __e2 = ref box.Slot(held.Add(__e1));\nSink.Unit();\nreturn __e2 = Sink.Pick(Standard.Void.Instance);")]
    [InlineData("assigned inside a call", "return Sink.Two(box.Slot(held.Add(__e1)) = 7);")]
    public void AnAwaitedArgumentOfAWrittenReferenceIsTakenAheadOfTheCallThatReturnsIt(string form, string expected)
    {
        var node = HandBuiltModel.Node();
        var slot = new Method("Slot", f.Int32, [new Parameter("i", f.Int32)], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        var run = new Method("Unit", Void(), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var two = new Method("Two", f.Int32, [new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression value = form == "assigned after a hoisted value" ? f.Call(Pick(), f.Call(run)) : HandBuiltModel.Literal(f.Int32, 7L);

        var emitted = EmitHeld(receiver =>
        {
            var target = new InvocationExpression(node, new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, f.Int32),
                [form == "assigned at an element" ? ElementOfField(receiver, awaits: true, HandBuiltModel.Struct("Pair")) : Add(receiver, awaits: true)], f.Int32, slot, [f.Int32]);
            Expression write = form == "compounded"
                ? new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None)
                : new AssignmentExpression(node, target, value, f.Int32);
            return form == "assigned inside a call" ? f.Call(two, write) : write;
        });

        Assert.Equal("_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\n" + expected, emitted);
    }

    [Theory]
    [InlineData("assigned", true)]
    [InlineData("compounded", true)]
    [InlineData("coalesced", true)]
    [InlineData("assigned to a field", true)]
    [InlineData("compounded into a field", true)]
    [InlineData("assigned beside another await", true)]
    [InlineData("assigned from an arm", true)]
    [InlineData("assigned from an entry", true)]
    [InlineData("called on", true)]
    [InlineData("assigned after an await ahead", true)]
    [InlineData("assigned without an await", false)]
    public void AReturnedReferenceIsNotReachedAfterAHeldReceiverAwaits(string form, bool refused)
    {
        var findings = Returned(form, held => held);

        Assert.Equal(refused ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [InlineData("assigned")]
    [InlineData("compounded into a field")]
    [InlineData("called on")]
    public void AReturnedReferenceIsNotReachedAfterAMemberOfASelectionAwaits(string form)
    {
        var node = HandBuiltModel.Node();
        var selection = new CoalesceExpression(node, Ref(f.Local("a", f.Optional(ticket))), Ref(f.Local("b", ticket)), ticket);

        var finding = Assert.Single(Returned(form, _ => selection));

        Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, finding.Number);
    }

    [Fact]
    public void AnExtensionCopiesTheReturnedReceiverBeforeTheHeldReceiverAwaits()
    {
        var node = HandBuiltModel.Node();
        var pair = HandBuiltModel.Struct("Pair");
        var slot = new Method("Slot", pair, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        var returned = new InvocationExpression(node, new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, pair), [], pair, slot, []);
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "PairExtensions",
            ResolvedReceiverType = pair,
            Receiver = new LocalVariable("self", pair) { IsReceiver = true },
        };
        var show = new Method("Show", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringBlock = block };

        var emitted = EmitHeld(receiver => new InvocationExpression(node, new MemberAccessExpression(node, returned, show.Name, f.Int32),
            [Add(receiver, awaits: true)], f.Int32, show, [f.Int32]));

        Assert.Matches(@"(?s)^Pair (\w+) = box\.Slot\(\);.*held = new Ticket\(\).*await pending;.*return PairExtensions\.Show\(\1, held\.Add\(\w+\)\);$", emitted);
    }

    [Theory]
    [InlineData("read", false, "return MistOwnership.Lent(ref held, new Ticket(), ref owed).Inner[1];")]
    [InlineData("read", true, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nreturn held.Inner[__e1];")]
    [InlineData("copyable", false, "return MistOwnership.Lent(ref held, new Ticket(), ref owed).Inner[1];")]
    [InlineData("copyable", true, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nreturn held.Inner[__e1];")]
    [InlineData("nested", true, "int __e1 = Sink.Risky();\n_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e2 = await pending;\nreturn __e1 + held.Inner[__e2];")]
    [InlineData("selected", true, @"(?s)^int (\w+) = 0;.*held = new Ticket\(\).*\1 = 1;.*int (\w+) = await pending;\s*return \(\(\1 == 0 \? ref held : ref other\)\.Inner\)\[\2\];$")]
    [InlineData("entry", true, @"(?s)^Box (\w+) = new Box\(\);.*held = new Ticket\(\).*await pending;.*\1\.Count = held\.Inner\[\w+\];.*return \1;$")]
    public void AnElementOfAFieldIsReadFromTheHeldOwnerAfterItsIndexAwaits(string form, bool awaits, string expected)
    {
        var node = HandBuiltModel.Node();
        var emitted = EmitHeld(owner => form switch
        {
            "nested" => new BinaryExpression(node, f.Call(f.Risky), BinaryOperatorKind.Add, ElementOfField(owner, awaits), f.Int32),
            "selected" => ElementOfField(new SwitchExpression(node, f.Condition(),
            [
                new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, owner),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(f.Local("other", ticket))),
            ], ticket), awaits),
            "entry" => new NewExpression(node, f.Box, [], null, [new ObjectInitializerAssignment(node, "Count", ElementOfField(owner, awaits), f.Int32)], []),
            "copyable" => ElementOfField(owner, awaits, HandBuiltModel.Struct("Pair")),
            _ => ElementOfField(owner, awaits),
        });

        if(expected.StartsWith("(?s)", StringComparison.Ordinal))
        {
            Assert.Matches(expected, emitted);
            return;
        }

        Assert.Equal(expected, emitted);
    }

    [Fact]
    public void AnInitializerEntryWhoseLastArgumentStillAwaitsFollowsTheConstruction()
    {
        var emitted = EmitHeld(receiver => new NewExpression(HandBuiltModel.Node(), f.Box, [], null,
            [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", Add(receiver, Ahead(), Pending()), f.Int32)], []));

        Assert.Matches(@"(?s)^Box \w+ = new Box\(\);.*held = new Ticket\(\).*await pending", emitted);
    }

    [Fact]
    public void PlanningNestedEntriesDoesNotRepeatForEachLevelAroundThem()
    {
        var shallow = Reads(4);

        Assert.InRange(Reads(8), shallow, 8 * shallow);
    }

    private int Reads(int depth)
    {
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        var innermost = new CountedArguments([Unit()]);
        Expression value = new InvocationExpression(HandBuiltModel.Node(), f.Call(Pick()).Receiver, innermost, f.Int32, Pick(), [Void()]);
        for(var level = 0; level < depth; level++)
        {
            var receiver = Made((MemberType)ticket);
            LifetimeLowering.AdoptLent(receiver, $"held{level}", $"owed{level}");
            var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", value, f.Int32);
            var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
            var made = new NewExpression(HandBuiltModel.Node(), f.Box, [], null, [entry], []);
            value = Add(receiver, new MemberAccessExpression(HandBuiltModel.Node(), made, count.Name, f.Int32, member: new FieldResult(count, f.Box, [])));
        }

        _ = UnitHoisting.Plan(value);
        return innermost.Reads;
    }

    private ImmutableArray<Diagnostic> Returned(string form, Func<Expression, Expression> receiver)
    {
        var node = HandBuiltModel.Node();
        var held = Made((MemberType)ticket);
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(held, "held", "owed");
        var owner = receiver(held);
        var structure = HandBuiltModel.Struct("Pair");
        var field = new Field("Left", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = structure };
        IMistType type = form.Contains("field", StringComparison.Ordinal) || form == "called on" ? structure : form == "coalesced" ? f.Optional(f.Int32) : f.Int32;
        var slot = new Method("Slot", type, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        var returned = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, type), [], type, slot, []);
        Expression target = form.EndsWith("a field", StringComparison.Ordinal)
            ? new MemberAccessExpression(node, returned, field.Name, f.Int32, member: new FieldResult(field, structure, []))
            : returned;
        Expression value = form switch
        {
            "assigned beside another await" => new BinaryExpression(node, Add(owner, awaits: true), BinaryOperatorKind.Add, Pending(), f.Int32),
            "assigned from an arm" => new SwitchExpression(node, f.Condition(),
                [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Add(owner, awaits: true))], f.Int32),
            "assigned from an entry" => new NewExpression(node, f.Box, [], null, [new ObjectInitializerAssignment(node, "Count", Add(owner, awaits: true), f.Int32)], []),
            "assigned after an await ahead" => Add(owner, Ahead()),
            "assigned without an await" => Add(owner, awaits: false),
            _ => Add(owner, awaits: true),
        };
        var show = new Method("Show", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = structure };
        Expression use = form switch
        {
            "called on" => new InvocationExpression(node, new MemberAccessExpression(node, returned, show.Name, f.Int32), [value], f.Int32, show, [f.Int32]),
            _ when form.StartsWith("compounded", StringComparison.Ordinal) =>
                new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None),
            _ => new AssignmentExpression(node, target, value, type, form == "coalesced"),
        };
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(use, null, new CSharpWriter(), diagnostics);
        return diagnostics.ToImmutableArray();
    }

    private StructType Void()
    {
        return unit ??= new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
    }

    private Method Pick()
    {
        return new Method("Pick", f.Int32, [new Parameter("u", Void())], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private InvocationExpression Unit()
    {
        return Drop(f.Local("pending", f.ValueTaskOf(Void())));
    }

    private InvocationExpression Ahead()
    {
        return f.Call(Pick(), Unit());
    }

    private InvocationExpression Pending()
    {
        return Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));
    }

    private IndexExpression ElementOfField(Expression owner, bool awaits, IMistType? type = null)
    {
        var node = HandBuiltModel.Node();
        type ??= ticket;
        var inner = new Field("Inner", type, OwnershipKind.Owned, default) { DeclaringType = (MemberType)ticket };
        var read = new MemberAccessExpression(node, owner, inner.Name, type, member: new FieldResult(inner, ticket, []));
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = (MemberType)type };
        return new IndexExpression(node, read, awaits ? Pending() : HandBuiltModel.Literal(f.Int32, 1L), f.Int32) { Indexer = indexer };
    }

    private InvocationExpression Add(Expression receiver, params Expression[] arguments)
    {
        var parameters = arguments.Select((_, i) => new Parameter($"n{i}", f.Int32)).ToList();
        var add = new Method("Add", f.Int32, parameters, default) { DeclaringType = (MemberType)receiver.Type };
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, add.Name, f.Int32), arguments, f.Int32, add,
            [.. parameters.Select(parameter => parameter.Type)]);
    }

    private InvocationExpression Add(Expression receiver, bool awaits)
    {
        return Add(receiver, awaits ? Pending() : HandBuiltModel.Literal(f.Int32, 1L));
    }

    private string EmitHeld(Func<Expression, Expression> use)
    {
        var receiver = Made((MemberType)ticket);
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(receiver, "held", "owed");
        return Emit(use(receiver));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(expression, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n").Trim();
    }

    private sealed class CountedArguments(IReadOnlyList<Expression> arguments) : IReadOnlyList<Expression>
    {
        public int Reads { get; private set; }

        public int Count => arguments.Count;

        public Expression this[int index] => arguments[index];

        public IEnumerator<Expression> GetEnumerator()
        {
            Reads++;
            return arguments.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}