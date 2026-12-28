using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public IReadOnlyList<Diagnostic> OwnedBindingInitializedFrom(OwnershipKind tier)
    {
        var (box, n) = OwnedBox();
        var ext = Input("ext", box, tier);
        var b = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var bump = Method(probe, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, Ref(ext, 37)),
            new ExpressionStatement(Assign(Access(Ref(b), n), Literal(Integer, 1L))),
            new ReturnStatement(Access(Ref(b), n), Integer)), ext);
        return Judge(new OwnershipCheckAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> OwnedBindingReassignedFromAnExternal()
    {
        var (box, n) = OwnedBox();
        var ext = Input("ext", box, OwnershipKind.Borrowed);
        var b = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var bump = Method(probe, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, new NewExpression(Node(), box, [], box.ConstructorsList[0], [], [])),
            new ExpressionStatement(Assign(Ref(b), Ref(ext, 37))),
            new ReturnStatement(Access(Ref(b), n), Integer)), ext);
        return Judge(new OwnershipCheckAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> OwnedBindingMovedFromAnOwnedBinding()
    {
        var (box, n) = OwnedBox();
        var a = new LocalVariable("a", box) { Ownership = OwnershipKind.Owned };
        var b = new LocalVariable("b", box) { Ownership = OwnershipKind.Owned };
        var make = Method(probe, "Make", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(a, new NewExpression(Node(), box, [], box.ConstructorsList[0], [], [])),
            new LocalDeclarationStatement(b, Ref(a)),
            new ReturnStatement(Access(Ref(b), n), Integer)));
        return Judge(new OwnershipCheckAnalyzer(), make);
    }

    public IReadOnlyList<Diagnostic> OwnedMethodParameterFedABorrowedReference()
    {
        var (box, n) = OwnedBox();
        var kept = Input("b", box, OwnershipKind.Owned);
        var keep = Method(probe, "Keep", Integer, PureStatic, Returning(Access(Ref(kept), n)), kept);
        var ext = Input("ext", box, OwnershipKind.Borrowed);
        var bump = Method(probe, "Bump", Integer, PureStatic, Returning(Call(keep, null, 0, Ref(ext, 37))), ext);
        return Judge(new OwnershipCheckAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> OwnedConstructorParameterFed(OwnershipKind tier)
    {
        var (box, _) = OwnedBox();
        var source = Input("source", box, tier);
        var (holder, constructor) = OwningHolder(box);
        var h = new LocalVariable("h", holder);
        var bump = Method(probe, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, new NewExpression(Node(), holder, [Ref(source, 37)], constructor, [], [box])),
            new ReturnStatement(Literal(Integer, 1L), Integer)), source);
        return Judge(new OwnershipCheckAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> OwnedConstructorParameterFedALocal(OwnershipKind tier)
    {
        var (box, _) = OwnedBox();
        var (holder, constructor) = OwningHolder(box);
        var b = new LocalVariable("b", box) { Ownership = tier };
        var h = new LocalVariable("h", holder);
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, new NewExpression(Node(), box, [], box.ConstructorsList[0], [], [])),
            new LocalDeclarationStatement(h, new NewExpression(Node(), holder, [Ref(b, 37)], constructor, [], [box]))));
        return Judge(new OwnershipCheckAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> UnmarkedMethodStoresABorrowedParameterInAnOwnedField()
    {
        var (box, _) = OwnedBox();
        var node = HandBuiltModel.OwnedClass("Node");
        var slot = Field(node, "B", box, ownership: OwnershipKind.Owned);
        var x = Input("x", box, OwnershipKind.Borrowed);
        var take = Method(node, "Take", unit, Public, HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), slot), Ref(x, 37)))), x);
        return Judge(new OwnershipCheckAnalyzer(), take);
    }

    private (ClassType Box, Field Count) OwnedBox()
    {
        var owned = HandBuiltModel.OwnedClass("Box");
        var count = Field(owned, "N", Integer);
        _ = PureConstructor(owned);
        return (owned, count);
    }

    public IReadOnlyList<Diagnostic> RefReturningCall(OwnershipKind tier, bool throughLocal)
    {
        var slotted = HandBuiltModel.Class("Slotted");
        var number = HandBuiltModel.Struct("Num");
        var stored = Field(slotted, "N", number);
        var fresh = PureConstructor(slotted);
        var slot = Method(slotted, "Slot", number, LocalReadonly with { IsRef = true }, Returning(new FieldReferenceExpression(Node(), stored)));
        var c = tier is OwnershipKind.Owned ? new LocalVariable("c", slotted) { Ownership = tier } : Input("c", slotted, tier);
        var r = new LocalVariable("r", number) { IsRef = true };
        var statements = new List<Statement>();

        if(tier is OwnershipKind.Owned)
        {
            statements.Add(new LocalDeclarationStatement(c, new NewExpression(Node(), slotted, [], fresh, [], [])));
        }

        if(throughLocal)
        {
            statements.Add(new LocalDeclarationStatement(r, Call(slot, Ref(c), 0)));
            statements.Add(new ExpressionStatement(Assign(Ref(r, 37), Literal(number))));
        }
        else
        {
            statements.Add(new ExpressionStatement(Assign(Call(slot, Ref(c), 37), Literal(number))));
        }

        statements.Add(new ReturnStatement(Literal(Integer, 1L), Integer));
        LocalVariable[] inputs = tier is OwnershipKind.Owned ? [] : [c];
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block([.. statements]), inputs);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> PureMethodAdvancesAnIntrinsicEnumeratorCopy()
    {
        var enumerator = new StructType("Enumerator", "Standard", new Scope(null), null, null) { Modifiers = Public with { IsIntrinsic = true } };
        var moveNext = Method(enumerator, "MoveNext", boolean, Local with { IsIntrinsic = true }, null);
        var e = Input("e", enumerator);
        var peek = Method(probe, "Peek", boolean, PureStatic, Returning(Call(moveNext, Ref(e), 37)), e);
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesItsParamsArray()
    {
        var xs = Input("xs", ArrayOf(Integer));
        xs.Parameter!.IsFlattened = true;
        var fill = Method(probe, "Fill", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new IndexExpression(Node(37), Ref(xs), Literal(Integer, 0L), Integer), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), xs);
        return Judge(new PurityAnalyzer(), fill);
    }

    public ClassType Holding(bool ownedBox)
    {
        var wrap = HandBuiltModel.Class("Wrap");
        wrap.Modifiers = Public with { IsReadonly = true };
        _ = ownedBox ? Field(wrap, "Inner", box, ownership: OwnershipKind.Owned) : Field(wrap, "Size", Integer, isReadonly: true);
        return wrap;
    }

    public ClassType Settable()
    {
        var gauge = HandBuiltModel.Class("Gauge");
        gauge.Modifiers = Public with { IsReadonly = true };
        gauge.PropertiesList.Add(new Property("Level", Integer, Public)
        {
            DeclaringType = gauge,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
        return gauge;
    }

    public IReadOnlyList<Diagnostic> PureMethodStoresAReadonlyClass(ClassType stored)
    {
        var holder = HandBuiltModel.Class("Holder");
        var slot = Field(holder, "W", stored, ownership: OwnershipKind.Owned);
        var ext = Input("ext", stored);
        var h = new LocalVariable("h", holder);
        var bump = Method(probe, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, new NewExpression(Node(), holder, [], PureConstructor(holder), [], [])),
            new ExpressionStatement(Assign(Access(Ref(h), slot), Ref(ext, 37))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), ext);
        return Judge(new PurityAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> AllocatesADefaultableTypeChainingToAnImpureBase(IProgramAnalyzer analyzer, MemberModifiers modifiers)
    {
        var loud = HandBuiltModel.Class("Base");
        loud.ConstructorsList.Add(new Constructor("Base", loud, [], Public) { DeclaringType = loud, Body = HandBuiltModel.Block(WriteStatic(ticks)) });
        var derived = HandBuiltModel.Class("Derived", loud);
        var d = new LocalVariable("d", derived);
        var make = Method(probe, "Make", Integer, modifiers, HandBuiltModel.Block(
            new LocalDeclarationStatement(d, new NewExpression(Node(37), derived, [], null, [], null)),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        return Judge(analyzer, make);
    }

    public IReadOnlyList<Diagnostic> PureMethodReadsAStaticInitializedBy(bool impure)
    {
        var seed = HandBuiltModel.Class("Seed");
        var compute = Method(seed, "Compute", Integer, Static, HandBuiltModel.Block(
            impure ? WriteStatic(ticks) : new ExpressionStatement(Literal(Integer, 0L)),
            new ReturnStatement(Literal(Integer, 7L), Integer)));
        var value = Field(seed, "Value", Integer, isStatic: true, isReadonly: true);
        value.Initializer = Call(compute, null, 0);
        var read = Method(probe, "Read", Integer, PureStatic, Returning(StaticRead(value, 37)));
        return Judge(new PurityAnalyzer(), read);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAContextReader(bool declared)
    {
        var inner = Method(probe, "Inner", Integer, Static, Returning(Literal(Integer, 1L)));
        inner.ContextBindingsList.Add(new ContextBinding(Integer, "n"));
        var outer = Method(probe, "Outer", Integer, PureStatic, Returning(Call(inner, null, 37)));

        if(declared)
        {
            outer.ContextBindingsList.Add(new ContextBinding(Integer, "m"));
        }

        return Judge(new PurityAnalyzer(), outer);
    }

    public IReadOnlyList<Diagnostic> PlainFunctionMadeAmbientUnderAPureFunctionKey()
    {
        var promised = Function(pure: true, Integer, Integer);
        var plain = new LocalVariable("g", Function(pure: false, Integer, Integer));
        var ambient = new WithBlockStatement(Ref(plain, 37), HandBuiltModel.Block(), new LocalVariable("s", promised), promised);
        return model.Analyze(new AssignabilityAnalyzer(), ambient);
    }

    public IReadOnlyList<Diagnostic> PureMethodPassesParamsElementsThroughAnImpureConversion()
    {
        var fahrenheit = HandBuiltModel.Class("Fahrenheit");
        var celsius = HandBuiltModel.Class("Celsius");
        celsius.CastOperatorsList.Add(new CastOperator(fahrenheit, new Parameter("c", celsius), true, Static)
        {
            DeclaringType = celsius,
            Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(fahrenheit), fahrenheit)),
        });
        var fs = Input("fs", ArrayOf(fahrenheit));
        fs.Parameter!.IsFlattened = true;
        var count = Method(probe, "Count", Integer, PureStatic, Returning(Literal(Integer, 2L)), fs);
        var c = Input("c", celsius);
        var arguments = ImplicitConversions.AtParameters([Ref(c, 37), Ref(c, 38)], count, [fs.Type], model.Interner);
        var use = Method(probe, "Use", Integer, PureStatic,
            Returning(new InvocationExpression(Node(), new MethodReferenceExpression(Node(), count), arguments, Integer, count, [fs.Type])), c);
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAPureMemberOnALinearLocal()
    {
        var member = Method(handle, "Observe", unit, Pure, HandBuiltModel.Block(), Input("n", Integer));
        var h = new LocalVariable("h", handle);
        var use = Method(probe, "Use", unit, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, new NewExpression(Node(37), handle, [Literal(Integer, 1L)], handle.ConstructorsList[0], [], [Integer])),
            new ExpressionStatement(Call(member, Ref(h), 41, Literal(Integer, 2L)))));
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> PureMethodHoldsALinearWhoseDropHandsBackAnImpureLinear()
    {
        var boxed = HandBuiltModel.Class("Boxed");
        boxed.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        var held = Field(boxed, "Inner", handle, isReadonly: true);
        var fresh = PureConstructor(boxed);
        boxed.MethodsList.Add(new Method("Drop", handle, [], Pure) { DeclaringType = boxed, Body = Returning(new FieldReferenceExpression(Node(), held)) });
        var b = new LocalVariable("b", boxed);
        var use = Method(probe, "Use", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, new NewExpression(Node(37), boxed, [], fresh, [], [])),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> DeclaredPureDropOwesAnImpureFieldDrop(OwnershipKind tier)
    {
        var session = HandBuiltModel.Class("Session");
        session.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        _ = Field(session, "H", handle, ownership: tier);
        _ = PureConstructor(session);
        var drop = new Method("Drop", unit, [], Pure) { DeclaringType = session, DeclarationNode = Node(37), Body = HandBuiltModel.Block() };
        session.MethodsList.Add(drop);
        return Judge(new PurityAnalyzer(), drop);
    }

    public IReadOnlyList<Diagnostic> PureMethodDropsAGenericContainerOfAnImpureLinear()
    {
        var container = HandBuiltModel.Class("Gen<>");
        container.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        var element = new TypeParameter("T", 0, container.Scope, container);
        element.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        container.TypeParametersList.Add(element);
        _ = Field(container, "Item", element);
        var g = Input("g", model.Interner.GetOrCreateConstructedType(container, [handle]));
        var use = new Method("Use", Integer, [g.Parameter!], PureStatic) { DeclaringType = probe, DeclarationNode = Node(37), Body = Returning(Literal(Integer, 1L)) };
        probe.MethodsList.Add(use);
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> PureTypeAutoProperty(PropertyAccessor setter)
    {
        var stamped = HandBuiltModel.Class("P");
        stamped.Modifiers = Pure;
        stamped.PropertiesList.Add(new Property("X", Integer, Pure)
        {
            DeclaringType = stamped,
            DeclarationNode = Node(37),
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        });
        return model.Analyze(new PurityAnalyzer(), types: [stamped]);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAUniversalToString()
    {
        var universal = new ExtensionBlock("self", "Standard", new Scope(null), null) { ResolvedReceiverType = UnknownType.Instance };
        var toString = new Method("ToString", Text, [], Public) { Body = Returning(Literal(Text, "")) };
        universal.MethodsList.Add(toString);
        var v = Input("v", UnknownType.Instance);
        var show = Method(probe, "Show", Text, PureStatic,
            Returning(new InvocationExpression(Node(37), new MemberAccessExpression(Node(), Ref(v), "ToString", Text), [], Text, toString, [])), v);
        return model.Analyze(new PurityAnalyzer(), show.Body, [], probe, show, [universal]);
    }

    public IReadOnlyList<Diagnostic> PureMethodInterpolates(ClassType held)
    {
        var value = Input("value", held);
        var count = Input("count", Integer);
        var interpolated = new InterpolatedStringExpression(Node(),
            [new InterpolatedStringText("<"), new InterpolatedStringHole(Ref(value, 37)), new InterpolatedStringHole(Ref(count)), new InterpolatedStringText(">")], Text);
        var show = Method(probe, "Show", Text, PureStatic, Returning(interpolated), value, count);
        return Judge(new PurityAnalyzer(), show);
    }

    public IReadOnlyList<Diagnostic> GenericAllocatesItsTypeParameter(IProgramAnalyzer analyzer, MemberModifiers modifiers)
    {
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        var make = new Method("Make", parameter, [], modifiers)
        {
            DeclaringType = probe,
            Body = Returning(new NewExpression(Node(37), parameter, [], null, [], null)),
        };
        make.TypeParametersList.Add(parameter);
        probe.MethodsList.Add(make);
        return Judge(analyzer, make);
    }

    private static (ClassType Holder, Constructor Constructor) OwningHolder(ClassType box)
    {
        var holder = HandBuiltModel.OwnedClass("Holder");
        var inner = Field(holder, "Inner", box, ownership: OwnershipKind.Owned);
        var taken = Input("inner", box, OwnershipKind.Owned);
        var constructor = new Constructor("Holder", holder, [taken.Parameter!], Pure)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), inner), Ref(taken)))),
        };
        holder.ConstructorsList.Add(constructor);
        return (holder, constructor);
    }

    private ConstructedType ArrayOf(IMistType element)
    {
        return model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [element, model.Interner.GetOrCreateUnknownValue(Integer)]);
    }
}