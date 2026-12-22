using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StorageEffectsDecisionTests
{
    private readonly BindingFragments fragments = new();

    private TypeInterner Interner => fragments.Built.Interner;

    private ClassType Int32 => fragments.Built.Type("Int32");

    [Fact]
    public void AnAssignmentToABackingSlotWritesWhatThePropertysTypeMentions()
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        var t = box.TypeParametersList[0];
        var value = Property(box, "Value", t);
        var count = Property(box, "Count", Int32);

        var stores = Collect(Assign(new BackingFieldReferenceExpression(Node(), value), Local("value", t)), box);
        var counts = Collect(Assign(new BackingFieldReferenceExpression(Node(), count), Local("n", Int32)), box);
        var reads = Collect(new BackingFieldReferenceExpression(Node(), value), box);

        Assert.Equal(Set(t), stores.Direct);
        Assert.Empty(stores.Edges);
        Assert.Empty(counts.Direct);
        Assert.Empty(counts.Edges);
        Assert.Empty(reads.Direct);
        Assert.Empty(reads.Edges);
    }

    [Fact]
    public void AnIndexerReachedThroughAnotherTypesReceiverIsAnEdgeClosedByThatReceiver()
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        var t = box.TypeParametersList[0];
        var indexer = new Indexer(Int32, [new Parameter("index", Int32)], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        box.IndexersList.Add(indexer);
        var list = UnknownViewDecisionTests.Generic("List<>", null, "E");
        var derived = UnknownViewDecisionTests.Generic("Derived<>", null, "Y");
        var y = derived.TypeParametersList[0];
        derived.BaseType = Interner.GetOrCreateConstructedType(box, [Interner.GetOrCreateConstructedType(list, [y])]);
        var holder = UnknownViewDecisionTests.Generic("Holder<>", null, "V");
        var v = holder.TypeParametersList[0];
        var held = Local("held", Interner.GetOrCreateConstructedType(box, [v]));
        var inherited = Local("inherited", Interner.GetOrCreateConstructedType(derived, [v]));

        var stores = Collect(Assign(Index(held, indexer), One()), holder);
        var peeks = Collect(Index(held, indexer), holder);
        var storesInherited = Collect(Assign(Index(inherited, indexer), One()), holder);

        Assert.Empty(stores.Direct);
        var write = Assert.Single(stores.Edges);
        Assert.Same(indexer, write.Callee);
        Assert.Equal(StorageAccess.Write, write.Side);
        Assert.Same(v, write.Substitution.Apply(t, Interner));
        var read = Assert.Single(peeks.Edges);
        Assert.Equal(StorageAccess.Read, read.Side);
        Assert.Same(v, read.Substitution.Apply(t, Interner));
        Assert.Empty(storesInherited.Direct);
        var through = Assert.Single(storesInherited.Edges);
        Assert.Equal(StorageAccess.Write, through.Side);
        Assert.Same(Interner.GetOrCreateConstructedType(list, [v]), through.Substitution.Apply(t, Interner));
    }

    [Fact]
    public void AnInheritedPropertyIsClosedThroughTheBasesItWasReachedThrough()
    {
        var baseType = UnknownViewDecisionTests.Generic("Base<>", null, "X");
        var x = baseType.TypeParametersList[0];
        var slot = Property(baseType, "Slot", x);
        var list = UnknownViewDecisionTests.Generic("List<>", null, "E");
        var derived = UnknownViewDecisionTests.Generic("Derived<>", null, "Y");
        var y = derived.TypeParametersList[0];
        var stepped = Interner.GetOrCreateConstructedType(baseType, [Interner.GetOrCreateConstructedType(list, [y])]);
        derived.BaseType = stepped;
        var holder = UnknownViewDecisionTests.Generic("Holder<>", null, "V");
        var v = holder.TypeParametersList[0];
        var receiver = Local("held", Interner.GetOrCreateConstructedType(derived, [v]));
        var reached = new MemberAccessExpression(Node(), receiver, slot.Name, slot.Type, member: new PropertyResult(slot, baseType, [stepped]));
        var bare = new PropertyReferenceExpression(Node(), slot) { BaseConstructions = [stepped] };

        var throughReceiver = Collect(Assign(reached, Local("value", v)), holder);
        var fromInside = Collect(Assign(bare, Local("value", y)), derived);

        Assert.Empty(throughReceiver.Direct);
        var outside = Assert.Single(throughReceiver.Edges);
        Assert.Same(slot, outside.Callee);
        Assert.Equal(StorageAccess.Write, outside.Side);
        Assert.Same(Interner.GetOrCreateConstructedType(list, [v]), outside.Substitution.Apply(x, Interner));
        Assert.Empty(fromInside.Direct);
        var inside = Assert.Single(fromInside.Edges);
        Assert.Equal(StorageAccess.Write, inside.Side);
        Assert.Same(Interner.GetOrCreateConstructedType(list, [y]), inside.Substitution.Apply(x, Interner));
    }

    /// <summary>
    /// Unknown-type Requirement 9: a callee with no body to read is judged by what is passed to it, so a
    /// parameter typed <c>Object</c> hides nothing. The control is a class method with a body; class
    /// methods are statically dispatched (class-inheritance introduction), so that call is fully
    /// determined and is read through an edge instead.
    /// </summary>
    [Fact]
    public void ACalleeWithoutABodyWritesWhatItsArgumentsMentionAndNotWhatItsSignatureNames()
    {
        var sink = new AbstractType("Sink<>", "Probe", new Scope(null), null, null);
        var s = new TypeParameter("S", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(s);
        var accept = ObjectMethod(sink, "Accept", body: null);
        var recorder = UnknownViewDecisionTests.Generic("Recorder<>", null, "R");
        var r = recorder.TypeParametersList[0];
        var observe = ObjectMethod(recorder, "Observe", HandBuiltModel.Block());
        var list = UnknownViewDecisionTests.Generic("List<>", null, "E");
        var holder = UnknownViewDecisionTests.Generic("Holder<>", null, "V");
        var v = holder.TypeParametersList[0];
        var target = Local("sink", Interner.GetOrCreateConstructedType(sink, [v]));
        var recording = Local("recorder", Interner.GetOrCreateConstructedType(recorder, [v]));
        var items = Local("items", Interner.GetOrCreateConstructedType(list, [v]));

        var hands = Collect(Call(target, accept, items), holder);
        var counts = Collect(Call(target, accept, One()), holder);
        var reads = Collect(Call(recording, observe, items), holder);

        Assert.Equal(Set(v), hands.Direct);
        Assert.Empty(hands.Edges);
        Assert.Empty(counts.Direct);
        Assert.Empty(counts.Edges);
        Assert.Empty(reads.Direct);
        var edge = Assert.Single(reads.Edges);
        Assert.Same(observe, edge.Callee);
        Assert.Same(v, edge.Substitution.Apply(r, Interner));
    }

    [Fact]
    public void ADefaultIsReadForACallOnlyWhereTheReceiversClassIsKnown()
    {
        var (sink, observe) = SinkWithDefault();
        var plain = Conformer("Plain<>", sink);
        var holder = UnknownViewDecisionTests.Generic("Holder<>", null, "V");
        var v = holder.TypeParametersList[0];
        var items = Local("items", Interner.GetOrCreateConstructedType(UnknownViewDecisionTests.Generic("List<>", null, "E"), [v]));
        var closedSink = Interner.GetOrCreateConstructedType(sink, [v]);
        var closedPlain = Interner.GetOrCreateConstructedType(plain, [v]);
        var clone = HandBuiltModel.Newtype("Clone<>", plain);
        var w = new TypeParameter("W", 0, clone.Scope, null);
        clone.TypeParametersList.Add(w);
        clone.SourceType = Interner.GetOrCreateConstructedType(plain, [w]);

        IMistType[] open = [closedSink, Bounded(closedSink), Bounded(Int32, closedSink)];
        IMistType[] known = [closedPlain, Bounded(closedPlain), Bounded(Bounded(closedPlain)), Bounded(closedSink, closedPlain), Interner.GetOrCreateConstructedType(clone, [v])];

        foreach(var receiver in open)
        {
            var hands = Collect(Call(Local("sink", receiver), observe, items), holder);
            var counts = Collect(Call(Local("sink", receiver), observe, One()), holder);

            Assert.Equal(Set(v), hands.Direct);
            Assert.Same(observe, Assert.Single(hands.Edges).Callee);
            Assert.Empty(counts.Direct);
        }

        foreach(var receiver in known)
        {
            var hands = Collect(Call(Local("sink", receiver), observe, items), holder);

            Assert.Empty(hands.Direct);
            Assert.Same(observe, Assert.Single(hands.Edges).Callee);
        }

        var bare = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), observe), [Local("value", sink.TypeParametersList[0])], Int32, observe, parameterTypes: null);
        Assert.Equal(Set(sink.TypeParametersList[0]), Collect(bare, sink).Direct);
        Assert.Empty(Collect(bare, plain).Direct);
    }

    [Fact]
    public void ACallOnAClassThatQualifiesTheSlotIsAnEdgeToTheQualifiedMember()
    {
        var (sink, observe) = SinkWithDefault();
        var plain = Conformer("Plain<>", sink);
        var p = plain.TypeParametersList[0];
        var filler = new Method("Observe", Int32, [new Parameter("value", fragments.Built.Type("Object"))], DeclarationFragments.Public)
        {
            DeclaringType = plain,
            Scope = new MethodScope(plain.Scope),
            Body = HandBuiltModel.Block(),
            ImplementedClosing = Interner.GetOrCreateConstructedType(sink, [p]),
        };
        plain.MethodsList.Add(filler);
        var holder = UnknownViewDecisionTests.Generic("Holder<>", null, "V");
        var v = holder.TypeParametersList[0];
        var target = Local("target", Interner.GetOrCreateConstructedType(plain, [v]));

        var hands = Collect(Call(target, observe, Local("value", v)), holder);

        Assert.Empty(hands.Direct);
        var edge = Assert.Single(hands.Edges, edge => ReferenceEquals(edge.Callee, filler));
        Assert.Same(v, edge.Substitution.Apply(p, Interner));
    }

    private (AbstractType Sink, Method Observe) SinkWithDefault()
    {
        var sink = new AbstractType("Sink<>", "Probe", new Scope(null), null, null);
        sink.TypeParametersList.Add(new TypeParameter("S", 0, sink.Scope, sink));
        return (sink, ObjectMethod(sink, "Observe", HandBuiltModel.Block()));
    }

    private ClassType Conformer(string name, AbstractType sink)
    {
        var conformer = UnknownViewDecisionTests.Generic(name, null, "P");
        conformer.BaseAbstractTypes.Add(Interner.GetOrCreateConstructedType(sink, [conformer.TypeParametersList[0]]));
        return conformer;
    }

    private static TypeParameter Bounded(params IMistType[] bounds)
    {
        var parameter = new TypeParameter("B", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(bounds.Select(bound => new TypeConstraint(bound)));
        return parameter;
    }

    private StorageEffect Collect(Expression expression, MistType owner)
    {
        var effect = new StorageEffect();
        new StorageEffects(fragments.Built.Model).Collect(HandBuiltModel.Block(new ExpressionStatement(expression)), owner, effect);
        return effect;
    }

    private Method ObjectMethod(MemberType owner, string name, Block? body)
    {
        var method = new Method(name, Int32, [new Parameter("value", fragments.Built.Type("Object"))], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = body,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Property Property(ClassType owner, string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(Int32, 1);
    }

    private static IndexExpression Index(Expression receiver, Indexer indexer)
    {
        return new IndexExpression(Node(), receiver, HandBuiltModel.Literal(indexer.ParametersList[0].Type, 0), indexer.Type) { Indexer = indexer };
    }

    private static InvocationExpression Call(Expression receiver, Method method, Expression argument)
    {
        var callee = new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(), callee, [argument], method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(Node(), target, value, target.Type);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable(name, type));
    }

    private static HashSet<TypeParameter> Set(params TypeParameter[] parameters)
    {
        return new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
    }

    private static SyntaxNode Node()
    {
        return HandBuiltModel.Node();
    }
}