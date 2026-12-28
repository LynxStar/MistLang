using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public enum ListOperation
    {
        Contains,
        Sort,
    }

    public enum ElementKind
    {
        Equatable,
        Comparable,
        Clr,
        Intrinsic,
    }

    private ClassType Element(ElementKind kind)
    {
        if(kind is ElementKind.Intrinsic)
        {
            return Integer;
        }

        if(kind is ElementKind.Clr)
        {
            return HandBuiltModel.Class("Endpoint");
        }

        var contract = kind is ElementKind.Equatable ? "IEquatable<>" : "IComparable<>";
        var item = new ClassType("Item", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(40));
        item.BaseAbstractTypes.Add(new AbstractType(contract, "System", new Scope(null), null, null));
        _ = PureConstructor(item);
        var other = Input("other", item);
        _ = kind is ElementKind.Equatable
            ? Method(item, "Equals", boolean, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(boolean, true), boolean)), other)
            : Method(item, "CompareTo", Integer, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 0L), Integer)), other);
        return item;
    }

    public IReadOnlyList<Diagnostic> ListComparison(ListOperation operation, ElementKind elementKind)
    {
        var element = Element(elementKind);
        var list = model.Type("List<>");
        list.Modifiers = Public with { IsIntrinsic = true };
        var held = new TypeParameter("T", 0, list.Scope, list);
        list.TypeParametersList.Add(held);
        var fresh = new Constructor("List", list, [], Pure with { IsIntrinsic = true }) { DeclaringType = list };
        list.ConstructorsList.Add(fresh);
        var item = Input("item", held);
        var called = operation is ListOperation.Sort
            ? Method(list, "Sort", unit, Local with { IsIntrinsic = true }, null)
            : Method(list, "Contains", boolean, LocalReadonly with { IsIntrinsic = true }, null, item);
        var closed = model.Interner.GetOrCreateConstructedType(list, [element]);
        var l = new LocalVariable("l", closed);
        var probed = Input("probed", element);
        Expression[] arguments = operation is ListOperation.Sort ? [] : [Ref(probed)];
        var compare = Method(probe, "Compare", unit, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(l, new NewExpression(Node(), closed, [], fresh, [], [])),
            new ExpressionStatement(Call(called, Ref(l), 37, arguments))), probed);
        return Judge(new PurityAnalyzer(), compare, element);
    }

    public IReadOnlyList<Diagnostic> AnonymousTypeEqualityDispatchesToIEquatable()
    {
        var item = Element(ElementKind.Equatable);
        var shape = new AnonymousType(["A"], [item]);
        var a = new LocalVariable("a", shape);
        var b = new LocalVariable("b", shape);
        var fresh = item.ConstructorsList[0];
        var same = Method(probe, "Same", boolean, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(a, new AnonymousObjectExpression(Node(), [new NewExpression(Node(), item, [], fresh, [], [])], shape)),
            new LocalDeclarationStatement(b, new AnonymousObjectExpression(Node(), [new NewExpression(Node(), item, [], fresh, [], [])], shape)),
            new ReturnStatement(new BinaryExpression(Node(37), Ref(a), BinaryOperatorKind.Equal, Ref(b), boolean), boolean)));
        return Judge(new PurityAnalyzer(), same, item);
    }

    public IReadOnlyList<Diagnostic> SlotImplementationContextClauseHiddenByAbstractDispatch()
    {
        var shape = Contract("IShape");
        var slot = Method(shape, "Area", Integer, Public, null);
        var square = Implementer("Sq", shape);
        var area = Method(square, "Area", Integer, Public, Returning(Literal(Integer, 1L)));
        area.ContextBindingsList.Add(new ContextBinding(Integer, "n"));
        var s = Input("s", shape);
        var measure = Method(probe, "Measure", Integer, PureStatic, Returning(Call(slot, Ref(s), 37)), s);
        return Judge(new PurityAnalyzer(), measure, shape, square);
    }

    public IReadOnlyList<Diagnostic> DerivedOverAnImpureBaseConstructor(bool newed)
    {
        var root = HandBuiltModel.Class("Base");
        root.ConstructorsList.Add(new Constructor("Base", root, [], Public) { DeclaringType = root, Body = HandBuiltModel.Block(WriteStatic(ticks)) });
        root.DefaultBlock = new DefaultBlock([], DeclarationFragments.At<DefaultBlockDeclarationNode>());
        var derived = HandBuiltModel.Class("Derived", root);
        var d = new LocalVariable("d", derived);
        Expression made = newed ? new NewExpression(Node(37), derived, [], null, [], []) : new DefaultExpression(Node(37), derived);
        var make = Method(probe, "Make", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(d, made),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        return Judge(new PurityAnalyzer(), make);
    }

    public IReadOnlyList<Diagnostic> PureGetOnASettableAutoProperty()
    {
        var tally = HandBuiltModel.Class("Tally");
        tally.PropertiesList.Add(new Property("V", Integer, Public)
        {
            DeclaringType = tally,
            DeclarationNode = Node(37),
            Getter = new PropertyAccessor { IsAuto = true, OwnModifiers = Pure },
            Setter = new PropertyAccessor { IsAuto = true },
        });
        return model.Analyze(new PurityAnalyzer(), types: [tally]);
    }

    public IReadOnlyList<Diagnostic> AbstractSlotAttributedToTheFirstOverloadATypeParameterAgreesWith()
    {
        var getter = Contract("IGet");
        var slot = Method(getter, "Get", Integer, Public, null, Input("x", Integer));
        var pair = Implementer("Pair<>", getter);
        var parameter = new TypeParameter("T", 0, pair.Scope, pair);
        pair.TypeParametersList.Add(parameter);
        _ = Method(pair, "Get", Integer, Public, Returning(Literal(Integer, 0L)), Input("x", parameter));
        _ = Method(pair, "Get", Integer, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 1L), Integer)), Input("x", Integer));
        var g = Input("g", getter);
        var call = Method(probe, "Call", Integer, PureStatic, Returning(Call(slot, Ref(g), 37, Literal(Integer, 5L))), g);
        return Judge(new PurityAnalyzer(), call, getter, pair);
    }

    public IReadOnlyList<Diagnostic> AbstractSlotAttributedToAnotherConformancesWithMapping()
    {
        var quiet = Contract("IQuiet");
        var quietSlot = Method(quiet, "Get", Integer, Public, null);
        var loud = Contract("ILoud");
        var loudSlot = Method(loud, "Get", Integer, Public, null);
        var thing = HandBuiltModel.Class("Thing");
        var calm = Method(thing, "Calm", Integer, Public, Returning(Literal(Integer, 1L)));
        var shout = Method(thing, "Shout", Integer, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 2L), Integer)));
        thing.ConformancesList.Add(new ConformanceDeclaration(thing, quiet, "Probe", [new MethodMapping(calm, quietSlot, quiet)], [], Node()));
        thing.ConformancesList.Add(new ConformanceDeclaration(thing, loud, "Probe", [new MethodMapping(shout, loudSlot, loud)], [], Node()));
        var g = Input("g", loud);
        var call = Method(probe, "Call", Integer, PureStatic, Returning(Call(loudSlot, Ref(g), 37)), g);
        return Judge(new PurityAnalyzer(), call, quiet, loud, thing);
    }

    public IReadOnlyList<Diagnostic> AbstractIndexerImplementedInAGenericBaseClass()
    {
        var indexed = Contract("IIdx");
        var slot = new Indexer(Integer, [new Parameter("i", Integer)], Public) { DeclaringType = indexed, Getter = new PropertyAccessor() };
        indexed.IndexersList.Add(slot);
        var root = HandBuiltModel.Class("Base<>");
        root.TypeParametersList.Add(new TypeParameter("T", 0, root.Scope, root));
        root.IndexersList.Add(new Indexer(Integer, [new Parameter("i", Integer)], Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 7L), Integer)) },
        });
        var derived = HandBuiltModel.Class("Derived", model.Interner.GetOrCreateConstructedType(root, [Text]));
        derived.BaseAbstractTypes.Add(indexed);
        var x = Input("x", indexed);
        var at = Method(probe, "At", Integer, PureStatic,
            Returning(new IndexExpression(Node(37), Ref(x), Literal(Integer, 7L), Integer) { Indexer = slot }), x);
        return Judge(new PurityAnalyzer(), at, indexed, root, derived);
    }

    public IReadOnlyList<Diagnostic> AbstractMethodImplementedInAGenericBaseClass()
    {
        var getter = Contract("IGet");
        var slot = Method(getter, "Get", Integer, Public, null);
        var root = HandBuiltModel.Class("Base<>");
        var held = new TypeParameter("T", 0, root.Scope, root);
        root.TypeParametersList.Add(held);
        _ = Method(root, "Get", held, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 7L), Integer)));
        var derived = HandBuiltModel.Class("Derived", model.Interner.GetOrCreateConstructedType(root, [Integer]));
        derived.BaseAbstractTypes.Add(getter);
        var x = Input("x", getter);
        var at = Method(probe, "At", Integer, PureStatic, Returning(Call(slot, Ref(x), 37)), x);
        return Judge(new PurityAnalyzer(), at, getter, root, derived);
    }

    public IReadOnlyList<Diagnostic> PureGenericTypesFieldInitializer(bool overIntrinsicBase)
    {
        var log = HandBuiltModel.Class("Log");
        var note = Method(log, "Note", Integer, Static, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 1L), Integer)));
        var holder = HandBuiltModel.Class("PBox<>");
        holder.Modifiers = Pure;
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);

        if(overIntrinsicBase)
        {
            var bag = HandBuiltModel.Class("Bag<>");
            bag.Modifiers = Public with { IsIntrinsic = true };
            bag.TypeParametersList.Add(new TypeParameter("E", 0, bag.Scope, bag));
            holder.BaseType = new ConstructedType(bag, [Integer]);
        }

        _ = Field(holder, "Item", parameter);
        var stamp = Field(holder, "Stamp", Integer);
        stamp.Initializer = Call(note, null, 37);
        return model.Analyze(new PurityAnalyzer(), types: [holder]);
    }

    public IReadOnlyList<Diagnostic> GenericExtensionDeclaringPureToString()
    {
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = parameter };
        var closed = new Method("ToString", Text, [], Pure) { ClosedBlock = block };
        var x = Input("x", parameter);
        var show = Method(probe, "Text", Text, PureStatic,
            Returning(new InvocationExpression(Node(37), new MemberAccessExpression(Node(), Ref(x), "ToString", Text), [], Text, closed, [])), x);
        show.TypeParametersList.Add(parameter);
        return Judge(new PurityAnalyzer(), show);
    }

    public IReadOnlyList<Diagnostic> AbstractDefaultMethodsDeclaredPromise()
    {
        var bump = Contract("IBump");
        var slot = Method(bump, "Bump", Integer, Local, Returning(Literal(Integer, 0L)));
        var live = Implementer("Live", bump);
        var count = Field(live, "Count", Integer);
        _ = Method(live, "Bump", Integer, Public, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), count), Literal(Integer, 1L))),
            new ReturnStatement(new FieldReferenceExpression(Node(), count), Integer)));
        var p = Input("p", bump);
        var poke = Method(probe, "Poke", Integer, PureStatic, Returning(Call(slot, Ref(p), 37)), p);
        return Judge(new PurityAnalyzer(), poke, bump, live);
    }

    public IReadOnlyList<Diagnostic> ReadonlyDefaultMethodsReplacingMember()
    {
        var bump = Contract("IBump");
        _ = Method(bump, "Bump", Integer, Public with { IsReadonly = true }, Returning(Literal(Integer, 0L)));
        var live = Implementer("Live", bump, declared: true);
        var count = Field(live, "Count", Integer);
        _ = Method(live, "Bump", Integer, Public, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), count), Literal(Integer, 1L))),
            new ReturnStatement(new FieldReferenceExpression(Node(), count), Integer)));
        return model.Analyze(new ConformanceAnalyzer(), types: [bump, live]);
    }
}