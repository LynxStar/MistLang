using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> RoundFive(string name)
    {
        return name switch
        {
            "clone-taking-this-owned-of-a-frozen-source" => InsertedClone(takesThisOwned: true),
            "clone-returning-a-fresh-owned-copy" => InsertedClone(takesThisOwned: false),
            "ref-local-aliasing-a-field-of-a-captured-struct" => CapturedStructAliasedThroughAField(byRefArgument: false),
            "ref-argument-aliasing-a-field-of-a-captured-struct" => CapturedStructAliasedThroughAField(byRefArgument: true),
            "write-through-a-ref-local-into-an-owned-field" => WriteThroughARefIntoAnOwnedSlot(),
            "unmarked-write-through-a-ref-local-into-an-owned-field" => WriteThroughARefIntoAnOwnedSlot(unmarked: true),
            "readonly-base-narrowed-to-a-mutable-subclass" => ReadonlyBaseNarrowedToAMutableSubclass(),
            "owned-binding-stored-into-a-tuple-then-moved" => OwnedBindingStoredIntoATupleThenMoved(),
            "owned-return-of-a-local-moved-into-a-field" => OwnedReturnOfALocalMovedIntoAField(),
            "struct-ref-return-written-in-a-pure-method" => StructRefReturnWritten(readonlyMember: false),
            "struct-ref-return-written-in-a-readonly-member" => StructRefReturnWritten(readonlyMember: true),
            "enum-variant-of-a-class-holding-mutable-state" => EnumVariantOfAClassHoldingMutableState(),
            "frozen-local-reassigned" => FrozenBindingReassigned(FrozenSource.Local),
            "frozen-parameter-reassigned" => FrozenBindingReassigned(FrozenSource.Parameter),
            "params-array-reassigned" => FrozenBindingReassigned(FrozenSource.Params),
            "construction-whose-constructor-hands-out-this" => ConstructionHandingOutThis("moves"),
            "construction-whose-constructor-runs-a-bodiless-member-on-this" => ConstructionHandingOutThis("runs"),
            "construction-whose-constructor-keeps-this-to-itself" => ConstructionHandingOutThis("keeps"),
            "pure-owned-this-member-reading-its-own-field" => OwnedThisReadingItsOwnField(linear: false),
            "pure-owned-this-member-of-a-linear-type-reading-its-own-field" => OwnedThisReadingItsOwnField(linear: true),
            "pure-owned-this-member-writing-its-own-field" => OwnedThisWriting(throughOwnedField: false),
            "pure-owned-this-member-writing-through-an-owned-field" => OwnedThisWriting(throughOwnedField: true),
            _ => RoundFiveSites(name),
        };
    }

    private enum FrozenSource
    {
        Local,
        Parameter,
        Params,
    }

    private IReadOnlyList<Diagnostic> InsertedClone(bool takesThisOwned)
    {
        var copied = HandBuiltModel.Class("Copied");
        copied.Modifiers = Public with { IsOwned = true };
        var v = Field(copied, "V", integer);
        _ = PureConstructor(copied);
        var clone = new Method("Clone", copied, [], Pure)
        {
            DeclaringType = copied,
            Body = takesThisOwned ? Returning(new ThisExpression(Node(), copied)) : Returning(Fresh(copied)),
            ReturnOwnership = OwnershipKind.Owned,
        };

        if(takesThisOwned)
        {
            clone.DeclaredThisTier = ThisTier.Owned;
        }

        copied.MethodsList.Add(clone);
        var c = new LocalVariable("c", copied) { Ownership = OwnershipKind.Owned };
        var b = Input("b", copied, OwnershipKind.Frozen);
        var bump = Method(probe, "Bump", integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(c, new CloneExpression(Node(37), Ref(b))),
            new ExpressionStatement(Assign(Access(Ref(c), v), Literal(integer, 1L))),
            new ReturnStatement(Access(Ref(c), v), integer)), b);
        return Judge(new OwnershipAnalyzer(), bump);
    }

    private IReadOnlyList<Diagnostic> CapturedStructAliasedThroughAField(bool byRefArgument)
    {
        var inner = HandBuiltModel.Struct("Inner");
        var x = Field(inner, "X", integer);
        var outer = HandBuiltModel.Struct("Outer");
        var held = Field(outer, "In", inner);
        var s = new LocalVariable("s", outer);
        var step = Function(pure: true, integer, integer);
        var argument = new LocalVariable("n", integer);
        var lambda = new LambdaExpression(Node(), [argument], Access(Access(Ref(s), held, 37), x), null, false, step);
        var bumped = Input("x", integer, isRef: true);
        var bump = Method(probe, "Bump", unit, Static, HandBuiltModel.Block(), bumped);
        var r = new LocalVariable("r", inner) { IsRef = true };

        Statement[] alias = byRefArgument
            ? [new ExpressionStatement(Call(bump, null, 0, Access(Access(Ref(s), held), x)))]
            : [new LocalDeclarationStatement(r, Access(Ref(s), held)), new ExpressionStatement(Assign(Access(Ref(r), x), Literal(integer, 10L)))];

        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block([
            new LocalDeclarationStatement(s, Fresh(outer)),
            new LocalDeclarationStatement(new LocalVariable("f", step), lambda),
            .. alias]));
        return Judge(new PurityAnalyzer(), main);
    }

    private IReadOnlyList<Diagnostic> OwnedThisReadingItsOwnField(bool linear)
    {
        var ticket = HandBuiltModel.Class("Ticket");
        ticket.Modifiers = linear ? Public with { Discipline = SubstructuralDiscipline.Linear } : Public with { IsOwned = true };
        var id = Field(ticket, "Id", integer);
        if(linear)
        {
            _ = Method(ticket, "Drop", unit, Public, HandBuiltModel.Block(WriteStatic(ticks)));
        }

        var close = new Method("Close", integer, [], Pure)
        {
            DeclaringType = ticket,
            DeclarationNode = Node(37),
            DeclaredThisTier = ThisTier.Owned,
            Body = Returning(Access(new ThisExpression(Node(), ticket), id)),
        };
        ticket.MethodsList.Add(close);
        return Judge(new PurityAnalyzer(), close, ticket, clock);
    }

    private IReadOnlyList<Diagnostic> OwnedThisWriting(bool throughOwnedField)
    {
        var ticket = HandBuiltModel.Class("Ticket");
        ticket.Modifiers = Public with { IsOwned = true };
        var id = Field(ticket, "Id", integer);
        var held = Field(ticket, "In", box, ownership: OwnershipKind.Owned);
        var self = new ThisExpression(Node(), ticket);
        var target = throughOwnedField ? Access(Access(self, held), n, 37) : Access(self, id, 37);
        var close = Method(ticket, "Close", unit, Pure, HandBuiltModel.Block(new ExpressionStatement(Assign(target, Literal(integer, 9L)))));
        close.DeclaredThisTier = ThisTier.Owned;
        return Judge(new PurityAnalyzer(), close, ticket);
    }

    private IReadOnlyList<Diagnostic> WriteThroughARefIntoAnOwnedSlot(bool unmarked = false)
    {
        var holder = HandBuiltModel.Class("Holder");
        var held = Field(holder, "Held", box, ownership: OwnershipKind.Owned);
        _ = PureConstructor(holder);
        var ext = Input("ext", box, OwnershipKind.Borrowed);
        var h = OwnedLocal("h", holder);
        var r = new LocalVariable("r", box) { IsRef = true };

        Statement[] write = [new LocalDeclarationStatement(r, Access(Ref(h), held)), new ExpressionStatement(Assign(Ref(r), Ref(ext, 37)))];

        var hijack = Method(probe, "Hijack", integer, unmarked ? Static : PureStatic, HandBuiltModel.Block([
            new LocalDeclarationStatement(h, Fresh(holder)),
            .. write,
            new ReturnStatement(Literal(integer, 0L), integer)]), ext);
        return unmarked ? Judge(new OwnershipAnalyzer(), hijack) : Judge(new PurityAnalyzer(), hijack);
    }

    private IReadOnlyList<Diagnostic> ReadonlyBaseNarrowedToAMutableSubclass()
    {
        var shape = HandBuiltModel.Class("Shape");
        shape.Modifiers = Public with { IsReadonly = true };
        _ = PureConstructor(shape);
        var blob = HandBuiltModel.Class("Blob", shape);
        var v = Field(blob, "V", integer);
        _ = PureConstructor(blob);
        var s = Input("s", shape);
        var o = new LocalVariable("o", shape);
        var b = new LocalVariable("b", blob);
        var poke = Method(probe, "Poke", integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(o, Ref(s)),
            new ExpressionStatement(new IsPatternExpression(Node(), Ref(o), new TypeTestPattern(Node(), blob, b), boolean)),
            new ExpressionStatement(Assign(Access(Ref(b), v, 37), Literal(integer, 1L))),
            new ReturnStatement(Literal(integer, 0L), integer)), s);
        return Judge(new PurityAnalyzer(), poke);
    }

    private IReadOnlyList<Diagnostic> OwnedBindingStoredIntoATupleThenMoved()
    {
        var x = Input("x", box, OwnershipKind.Owned);
        var bump = Method(probe, "Bump", integer, PureStatic, Returning(Literal(integer, 1L)), x);
        var o = new LocalVariable("o", box) { Ownership = OwnershipKind.Owned };
        var pair = model.Interner.GetOrCreateTupleType([box, integer]);
        var t = new LocalVariable("t", pair);

        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(o, Fresh(box)),
            new LocalDeclarationStatement(t, new TupleLiteralExpression(Node(), [Ref(o), Literal(integer, 1L)], [null, null], pair)),
            new ExpressionStatement(Call(bump, null, 0, Ref(o, 37)))));
        return Judge(new OwnershipAnalyzer(), main);
    }

    private IReadOnlyList<Diagnostic> OwnedReturnOfALocalMovedIntoAField()
    {
        var nest = HandBuiltModel.Class("Nest");
        var last = Field(nest, "Last", box, ownership: OwnershipKind.Owned);
        _ = PureConstructor(nest);
        var b = OwnedLocal("b", box);
        var make = new Method("Make", box, [], Local)
        {
            DeclaringType = nest,
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(b, Fresh(box)),
                new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), last), Ref(b))),
                new ReturnStatement(Ref(b, 37), box)),
        };
        nest.MethodsList.Add(make);
        return Judge(new OwnershipAnalyzer(), make);
    }

    private IReadOnlyList<Diagnostic> StructRefReturnWritten(bool readonlyMember)
    {
        var slotted = HandBuiltModel.Struct("Slotted");
        var x = Field(slotted, "X", integer);
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = new MemberModifiers { IsOwned = true };
        var c = Field(holder, "C", slotted);
        _ = PureConstructor(holder);

        if(readonlyMember)
        {
            var slotRef = Method(holder, "SlotRef", slotted, Public with { IsRef = true }, Returning(new FieldReferenceExpression(Node(), c)));
            var peek = Method(holder, "Peek", integer, Public with { IsReadonly = true }, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Access(Call(slotRef, new ThisExpression(Node(), holder), 0), x, 37), Literal(integer, 1L))),
                new ReturnStatement(Literal(integer, 0L), integer)));
            return Judge(new ReadonlyAnalyzer(), peek);
        }

        var lent = Input("h", holder, OwnershipKind.Frozen);
        var slot = Method(probe, "Slot", slotted, Static with { IsRef = true }, Returning(Access(Ref(lent), c)), lent);
        var h = Input("h", holder, OwnershipKind.Frozen);
        var poke = Method(probe, "Poke", integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(Access(Call(slot, null, 0, Ref(h)), x, 37), Literal(integer, 1L))),
            new ReturnStatement(Literal(integer, 0L), integer)), h);
        return Judge(new PurityAnalyzer(), poke);
    }

    private IReadOnlyList<Diagnostic> EnumVariantOfAClassHoldingMutableState()
    {
        var tray = HandBuiltModel.Class("Tray");
        tray.Modifiers = Public with { IsReadonly = true };
        var items = Field(tray, "Items", bag);
        _ = PureConstructor(tray);
        var slot = HandBuiltModel.Enum("Slot", tray);
        var a = new EnumMember("A", false, Fresh(tray));
        slot.MembersList.Add(a);
        var t = new LocalVariable("t", slot);
        var variant = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), slot), "A", slot, member: new EnumMemberResult(a, slot));
        var add = bag.MethodsList.Find(method => method.Name == "Add")!;
        var fill = Method(probe, "Fill", integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(t, variant),
            new ExpressionStatement(Call(add, Access(Ref(t), items), 37, Literal(integer, 1L))),
            new ReturnStatement(Literal(integer, 0L), integer)));
        return Judge(new PurityAnalyzer(), fill);
    }

    private IReadOnlyList<Diagnostic> FrozenBindingReassigned(FrozenSource source)
    {
        var ext = Input("ext", box, OwnershipKind.Borrowed);

        if(source is FrozenSource.Params)
        {
            var outside = Input("outside", ArrayOf(integer));
            var xs = Input("xs", ArrayOf(integer));
            xs.Parameter!.IsFlattened = true;
            var sum = Method(probe, "Sum", integer, PureStatic, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Ref(xs), Ref(outside))),
                new ReturnStatement(new IndexExpression(Node(37), Ref(xs), Literal(integer, 0L), integer), integer)), outside, xs);
            return Judge(new PurityAnalyzer(), sum);
        }

        if(source is FrozenSource.Parameter)
        {
            var lent = Input("f", box, OwnershipKind.Frozen);
            var reread = Method(probe, "Peek", integer, PureStatic, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Ref(lent), Ref(ext))),
                new ReturnStatement(Access(Ref(lent), n, 37), integer)), lent, ext);
            return Judge(new PurityAnalyzer(), reread);
        }

        var mine = OwnedLocal("mine", box);
        var f = OwnedLocal("f", box, OwnershipKind.Frozen);
        var peek = Method(probe, "Peek", integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(mine, Fresh(box)),
            new LocalDeclarationStatement(f, Ref(mine)),
            new ExpressionStatement(Assign(Ref(f), Ref(ext))),
            new ReturnStatement(Access(Ref(f), n, 37), integer)), ext);
        return Judge(new PurityAnalyzer(), peek);
    }

    private IReadOnlyList<Diagnostic> ConstructionHandingOutThis(string constructs)
    {
        var leaker = HandBuiltModel.OwnedClass("Leaker");
        var v = Field(leaker, "V", integer);
        var registry = new ClassType("Registry", "System", new Scope(null), null, null) { Modifiers = Public with { IsClrProjected = true } };
        var keep = new Method("Keep", unit, [new Parameter("l", model.Type("Object"))], Static with { IsClrProjected = true }) { DeclaringType = registry };

        var peek = new Method("Peek", unit, [], Public) { DeclaringType = leaker };
        leaker.MethodsList.Add(peek);
        Statement body = constructs switch
        {
            "moves" => new ExpressionStatement(Call(keep, null, 0, new ThisExpression(Node(), leaker))),
            "runs" => new ExpressionStatement(Call(peek, new ThisExpression(Node(), leaker), 0)),
            _ => new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), v), Literal(integer, 1L))),
        };

        var constructor = new Constructor("Leaker", leaker, [], Public) { DeclaringType = leaker, Body = HandBuiltModel.Block(body) };
        leaker.ConstructorsList.Add(constructor);
        var x = OwnedLocal("x", leaker);
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(x, new NewExpression(Node(37), leaker, [], constructor, [], []))));
        return Judge(new OwnershipAnalyzer(), main);
    }
}