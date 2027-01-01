using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public enum CloneShape
    {
        ReturnsThis,
        TakesThisOwned,
        ReturnsFreshOwned,
    }

    public enum CloneDestination
    {
        Binding,
        Parameter,
        Receiver,
    }

    public enum FrozenSource
    {
        Local,
        Parameter,
        Params,
    }

    public IReadOnlyList<Diagnostic> InsertedClone(CloneShape shape, CloneDestination destination)
    {
        var copied = HandBuiltModel.OwnedClass("Copied");
        var v = Field(copied, "V", Integer);
        _ = PureConstructor(copied);
        var clone = new Method("Clone", copied, [], Pure)
        {
            DeclaringType = copied,
            Body = shape is CloneShape.ReturnsFreshOwned ? Returning(Fresh(copied)) : Returning(new ThisExpression(Node(37), copied)),
            ReturnOwnership = OwnershipKind.Owned,
            DeclaredThisTier = shape == CloneShape.TakesThisOwned ? ThisTier.Owned : ThisTier.ReadonlyRef,
        };

        copied.MethodsList.Add(clone);
        var c = new LocalVariable("c", copied) { Ownership = OwnershipKind.Owned };

        if(destination is CloneDestination.Receiver)
        {
            var peek = Method(copied, "Peek", Integer, Public with { IsReadonly = true }, HandBuiltModel.Block(
                new LocalDeclarationStatement(c, new CloneExpression(Node(37), new ThisExpression(Node(), copied))),
                new ReturnStatement(Access(Ref(c), v), Integer)));
            return CheckBodies(clone, peek);
        }

        var b = Input("b", copied, OwnershipKind.Frozen);

        if(destination is CloneDestination.Parameter)
        {
            var taken = Input("t", copied, OwnershipKind.Owned);
            var take = Method(probe, "Take", Integer, PureStatic, Returning(Access(Ref(taken), v)), taken);
            var via = Method(probe, "Via", Integer, PureStatic, Returning(Call(take, null, 0, new CloneExpression(Node(37), Ref(b)))), b);
            return CheckBodies(clone, via);
        }

        var bump = Method(probe, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(c, new CloneExpression(Node(37), Ref(b))),
            new ExpressionStatement(Assign(Access(Ref(c), v), Literal(Integer, 1L))),
            new ReturnStatement(Access(Ref(c), v), Integer)), b);
        return CheckBodies(clone, bump);
    }

    private IReadOnlyList<Diagnostic> CheckBodies(Method clone, Method caller)
    {
        return model.Analyze(new OwnershipCheckAnalyzer(),
        [
            new SourceRoot(clone.Body!, clone.DeclaringType, MistAssembly.Synthetic, clone),
            new SourceRoot(caller.Body!, caller.DeclaringType, MistAssembly.Synthetic, caller),
        ]);
    }

    public IReadOnlyList<Diagnostic> CapturedStructAliasedThroughAField(bool byRefArgument)
    {
        var inner = HandBuiltModel.Struct("Inner");
        var x = Field(inner, "X", Integer);
        var outer = HandBuiltModel.Struct("Outer");
        var held = Field(outer, "In", inner);
        var s = new LocalVariable("s", outer);
        var step = Function(pure: true, Integer, Integer);
        var argument = new LocalVariable("n", Integer);
        var lambda = new LambdaExpression(Node(), [argument], Access(Access(Ref(s), held, 37), x), null, false, step);
        var bumped = Input("x", Integer, isRef: true);
        var bump = Method(probe, "Bump", unit, Static, HandBuiltModel.Block(), bumped);
        var r = new LocalVariable("r", inner) { IsRef = true };

        Statement[] alias = byRefArgument
            ? [new ExpressionStatement(Call(bump, null, 0, Access(Access(Ref(s), held), x)))]
            : [new LocalDeclarationStatement(r, Access(Ref(s), held)), new ExpressionStatement(Assign(Access(Ref(r), x), Literal(Integer, 10L)))];

        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block([
            new LocalDeclarationStatement(s, Fresh(outer)),
            new LocalDeclarationStatement(new LocalVariable("f", step), lambda),
            .. alias]));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> WriteThroughARefIntoAnOwnedSlot(bool throughCall)
    {
        var holder = HandBuiltModel.Class("Holder");
        var held = Field(holder, "Held", box, ownership: OwnershipKind.Owned);
        _ = PureConstructor(holder);
        var heldRef = Method(holder, "HeldRef", box, Local with { IsRef = true }, Returning(new FieldReferenceExpression(Node(), held)));
        var ext = Input("ext", box);
        var h = new LocalVariable("h", holder);
        var r = new LocalVariable("r", box) { IsRef = true };

        Statement[] write = throughCall
            ? [new ExpressionStatement(Assign(Call(heldRef, Ref(h), 0), Ref(ext, 37)))]
            : [new LocalDeclarationStatement(r, Access(Ref(h), held)), new ExpressionStatement(Assign(Ref(r), Ref(ext, 37)))];

        var hijack = Method(probe, "Hijack", Integer, PureStatic, HandBuiltModel.Block([
            new LocalDeclarationStatement(h, Fresh(holder)),
            .. write,
            new ReturnStatement(Literal(Integer, 0L), Integer)]), ext);
        return Judge(new PurityAnalyzer(), hijack);
    }

    public IReadOnlyList<Diagnostic> RefLocalAliasingAnOwnedField()
    {
        var (box, _) = OwnedBox();
        var holder = HandBuiltModel.OwnedClass("Holder");
        var held = Field(holder, "Held", box);
        var h = new LocalVariable("h", holder);
        var alias = new LocalVariable("r", box) { IsRef = true };
        var method = Method(probe, "Alias", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, Fresh(holder)),
            new LocalDeclarationStatement(alias, Access(Ref(h), held, 37))));

        return Judge(new OwnershipCheckAnalyzer(), method);
    }

    public IReadOnlyList<Diagnostic> ReadonlyBaseNarrowedToAMutableSubclass()
    {
        var shape = HandBuiltModel.Class("Shape");
        shape.Modifiers = Public with { IsReadonly = true };
        _ = PureConstructor(shape);
        var blob = HandBuiltModel.Class("Blob", shape);
        var v = Field(blob, "V", Integer);
        _ = PureConstructor(blob);
        var s = Input("s", shape);
        var o = new LocalVariable("o", shape) { Ownership = OwnershipKind.Owned };
        var b = new LocalVariable("b", blob);
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(o, Ref(s)),
            new ExpressionStatement(new IsPatternExpression(Node(), Ref(o), new TypeTestPattern(Node(), blob, b), boolean)),
            new ExpressionStatement(Assign(Access(Ref(b), v, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), s);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> WithOwnedReturnOfThisThroughAnAlias()
    {
        var mine = new Method("Mine", box, [], Pure)
        {
            DeclaringType = box,
            Body = Returning(new ThisExpression(Node(), box)),
            ReturnOwnership = OwnershipKind.Owned,
            DeclaredThisTier = ThisTier.Owned,
        };
        box.MethodsList.Add(mine);
        var ext = Input("ext", box);
        var alias = new LocalVariable("alias", box);
        var taken = new LocalVariable("mine", box);
        var grab = Method(probe, "Grab", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(ext)),
            new LocalDeclarationStatement(taken, Call(mine, Ref(alias), 0)),
            new ExpressionStatement(Assign(Access(Ref(taken), n, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), ext);
        return Judge(new PurityAnalyzer(), grab);
    }

    public IReadOnlyList<Diagnostic> OwnedBindingStoredThenMoved(bool intoTuple)
    {
        var (box, _) = OwnedBox();
        var shelf = HandBuiltModel.Class("Shelf");
        var plain = Field(shelf, "Plain", model.Type("Object"));
        _ = PureConstructor(shelf);
        var x = Input("x", box, OwnershipKind.Owned);
        var bump = Method(probe, "Bump", Integer, PureStatic, Returning(Literal(Integer, 1L)), x);
        var sh = new LocalVariable("shelf", shelf);
        var o = new LocalVariable("o", box) { Ownership = OwnershipKind.Owned };
        var pair = model.Interner.GetOrCreateTupleType([box, Integer]);
        var t = new LocalVariable("t", pair);

        Statement stored = intoTuple
            ? new LocalDeclarationStatement(t, new TupleLiteralExpression(Node(), [Ref(o, 37), Literal(Integer, 1L)], [null, null], pair))
            : new ExpressionStatement(Assign(Access(Ref(sh), plain), Ref(o, 37)));

        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(sh, Fresh(shelf)),
            new LocalDeclarationStatement(o, Fresh(box)),
            stored,
            new ExpressionStatement(Call(bump, null, 0, Ref(o, 37)))));
        return Judge(new OwnershipCheckAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> OwnedReturnOfAFreshLocalKeptByAField()
    {
        var (box, _) = OwnedBox();
        var nest = HandBuiltModel.OwnedClass("Nest");
        var last = Field(nest, "Last", box);
        _ = PureConstructor(nest);
        var b = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var make = new Method("Make", box, [], Local)
        {
            DeclaringType = nest,
            DeclaredThisTier = ThisTier.Borrowed,
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(b, Fresh(box)),
                new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), last), Ref(b))),
                new ReturnStatement(Ref(b, 37), box)),
        };
        nest.MethodsList.Add(make);
        return Judge(new OwnershipCheckAnalyzer(), make);
    }

    public IReadOnlyList<Diagnostic> StructRefReturnWritten(bool readonlyMember)
    {
        var slotted = HandBuiltModel.Struct("Slotted");
        var x = Field(slotted, "X", Integer);
        var holder = HandBuiltModel.Class("Holder");
        var c = Field(holder, "C", slotted);
        _ = PureConstructor(holder);

        if(readonlyMember)
        {
            var slotRef = Method(holder, "SlotRef", slotted, Public with { IsRef = true }, Returning(new FieldReferenceExpression(Node(), c)));
            var peek = Method(holder, "Peek", Integer, Public with { IsReadonly = true }, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Access(Call(slotRef, new ThisExpression(Node(), holder), 0), x, 37), Literal(Integer, 1L))),
                new ReturnStatement(Literal(Integer, 0L), Integer)));
            return Judge(new ReadonlyAnalyzer(), peek);
        }

        var lent = Input("h", holder, OwnershipKind.Frozen);
        var slot = Method(probe, "Slot", slotted, Static with { IsRef = true }, Returning(Access(Ref(lent), c)), lent);
        var h = Input("h", holder, OwnershipKind.Frozen);
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(Access(Call(slot, null, 0, Ref(h)), x, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), h);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> EnumVariantOfAClassHoldingMutableState()
    {
        var tray = HandBuiltModel.Class("Tray");
        tray.Modifiers = Public with { IsReadonly = true };
        var items = Field(tray, "Items", bag, ownership: OwnershipKind.Owned);
        _ = PureConstructor(tray);
        var slot = HandBuiltModel.Enum("Slot", tray);
        var a = new EnumMember("A", false, Fresh(tray));
        slot.MembersList.Add(a);
        var t = new LocalVariable("t", slot);
        var variant = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), slot), "A", slot, member: new EnumMemberResult(a, slot));
        var add = bag.MethodsList.Find(method => method.Name == "Add")!;
        var fill = Method(probe, "Fill", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(t, variant),
            new ExpressionStatement(Call(add, Access(Ref(t), items), 37, Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new PurityAnalyzer(), fill);
    }

    public IReadOnlyList<Diagnostic> FrozenBindingReassigned(FrozenSource source)
    {
        var ext = Input("ext", box);

        if(source is FrozenSource.Params)
        {
            var outside = Input("outside", ArrayOf(Integer));
            var xs = Input("xs", ArrayOf(Integer));
            xs.Parameter!.IsFlattened = true;
            var sum = Method(probe, "Sum", Integer, PureStatic, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Ref(xs), Ref(outside))),
                new ReturnStatement(new IndexExpression(Node(37), Ref(xs), Literal(Integer, 0L), Integer), Integer)), outside, xs);
            return Judge(new PurityAnalyzer(), sum);
        }

        if(source is FrozenSource.Parameter)
        {
            var lent = Input("f", box, OwnershipKind.Frozen);
            var reread = Method(probe, "Peek", Integer, PureStatic, HandBuiltModel.Block(
                new ExpressionStatement(Assign(Ref(lent), Ref(ext))),
                new ReturnStatement(Access(Ref(lent), n, 37), Integer)), lent, ext);
            return Judge(new PurityAnalyzer(), reread);
        }

        var mine = new LocalVariable("mine", box) { Ownership = OwnershipKind.Owned };
        var f = new LocalVariable("f", box) { Ownership = OwnershipKind.Frozen };
        var peek = Method(probe, "Peek", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(mine, Fresh(box)),
            new LocalDeclarationStatement(f, Ref(mine)),
            new ExpressionStatement(Assign(Ref(f), Ref(ext))),
            new ReturnStatement(Access(Ref(f), n, 37), Integer)), ext);
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> ConstructionHandingOutThis(bool leaks)
    {
        var leaker = HandBuiltModel.OwnedClass("Leaker");
        var v = Field(leaker, "V", Integer);
        var keep = Method(probe, "Keep", unit, Static, HandBuiltModel.Block(), Input("l", leaker, OwnershipKind.Owned));

        Statement body = leaks
            ? new ExpressionStatement(Call(keep, null, 0, new ThisExpression(Node(37), leaker)))
            : new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), v), Literal(Integer, 1L)));

        var constructor = new Constructor("Leaker", leaker, [], Public) { DeclaringType = leaker, Body = HandBuiltModel.Block(body) };
        leaker.ConstructorsList.Add(constructor);
        var x = new LocalVariable("x", leaker) { Ownership = OwnershipKind.Owned };
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(x, new NewExpression(Node(37), leaker, [], constructor, [], []))));
        return CheckBodies(constructor, main);
    }
}