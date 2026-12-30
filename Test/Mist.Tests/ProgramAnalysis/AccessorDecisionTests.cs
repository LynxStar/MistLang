using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AccessorDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadWriteSlot_IsReadAndWritten(bool index)
    {
        var slot = new Slot(h, index, getter: true, setter: true);
        Check(HandBuiltModel.Block(Evaluate(Assign(slot.Access(), h.Literal(4L))), Need(slot.Access(), h.Int)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AReadWriteSlot_IsReadAndWrittenByOneStatement(bool index, bool coalescing)
    {
        var slot = new Slot(h, index, getter: true, setter: true, optional: coalescing);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), slot.Access(),
            coalescing ? h.Literal(5L) : h.Binary(slot.Access(), BinaryOperatorKind.Add, h.Literal(10L), h.Int), h.Int, coalescing);
        Check(HandBuiltModel.Block(Evaluate(assignment)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlot_IsUsedInTheDirectionItsAccessorAdmits(bool read)
    {
        var slot = new Slot(h, index: true, getter: read, setter: !read);
        Check(HandBuiltModel.Block(read ? Need(slot.Access(), h.Int) : Evaluate(Assign(slot.Access(), h.Literal(1L)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexerWhoseSiblingLacksAnAccessibleSetter_IsWritten(bool siblingPrivate)
    {
        var owner = HandBuiltModel.Class(siblingPrivate ? "Counter" : "Catalog");
        owner.IndexersList.Add(new Indexer(h.Int, [new Parameter("slot", h.Int)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
            Setter = siblingPrivate ? new PropertyAccessor { Accessibility = Accessibility.Private } : null,
        });
        var selected = new Indexer(h.String, [new Parameter("key", h.String)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        owner.IndexersList.Add(selected);
        var target = new IndexExpression(HandBuiltModel.Node(), Local(owner, "value"), h.Literal("a"), h.String)
        {
            Indexer = selected,
            ParameterType = h.String,
        };
        Check(HandBuiltModel.Block(Evaluate(Assign(target, h.Literal("b")))));
    }

    [Fact]
    public void AGetOnlyAutoPropertyAssignedInItsConstructor_IsAdmitted()
    {
        var owner = HandBuiltModel.Class("Seeded");
        var count = Property(owner, "Count", getter: true, auto: true);
        var made = new Property("Made", h.Int, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var own = HandBuiltModel.Block(
            Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), count), h.Literal(3L))),
            Evaluate(Assign(Access(new ThisExpression(HandBuiltModel.Node(), owner), count), h.Literal(4L))));
        var statics = HandBuiltModel.Block(
            Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), made), h.Literal(1L))));
        Check(own, owner, new Constructor("Seeded", owner, [], default) { DeclaringType = owner, Body = own });
        Check(statics, owner, new Constructor("Seeded", owner, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner, Body = statics });
        Check(HandBuiltModel.Block(Need(h.Binary(Access(Local(owner), count), BinaryOperatorKind.Add,
            Access(new TypeReferenceExpression(HandBuiltModel.Node(), owner), made), h.Int), h.Int)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProjectionOfAGetOnlySpreadProperty_IsRead(bool fixedArity)
    {
        var owner = HandBuiltModel.Class(fixedArity ? "Framed" : "Row");
        var tuple = h.Built.Interner.GetOrCreateTupleType([h.Int, h.String]);
        var name = fixedArity ? "Part" : "Slot";
        var aggregate = new Property(name, tuple, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        var target = new SpreadExpression(HandBuiltModel.Node(), new PropertyReferenceExpression(HandBuiltModel.Node(), aggregate), tuple);
        var body = HandBuiltModel.Block(Evaluate(Assign(target, Local(tuple, "values"))));
        Check(body, owner, new Constructor(owner.Name, owner, [], default) { DeclaringType = owner, Body = body });
        var receiver = Local(owner);
        var reads = new List<Statement>();
        for(var index = 0; index < (fixedArity ? 2 : 1); index++)
        {
            var type = tuple.ElementTypes[index];
            var projection = new Property(name + (index + 1), type, DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = aggregate.Getter,
                StorageSource = aggregate,
                StorageElementIndex = index,
            };
            var value = fixedArity ? (Expression)new PropertyReferenceExpression(HandBuiltModel.Node(), projection) : Access(receiver, projection);
            reads.Add(Need(value, type));
        }

        Check(HandBuiltModel.Block([.. reads]), fixedArity ? owner : null);
    }

    [Fact]
    public void AnElementAccessTheTargetSupplies_IsNotJudged()
    {
        var cells = Local(h.Sequence(length: 1), "cells");
        var access = new IndexExpression(HandBuiltModel.Node(), cells, h.Literal(0L), h.Int);
        Check(HandBuiltModel.Block(Evaluate(Assign(access, h.Literal(2L)))));
    }

    [Theory]
    [InlineData("stamped")]
    [InlineData("jar with size and spare")]
    [InlineData("jar with computed init")]
    [InlineData("derived crate")]
    [InlineData("initializer inside lambda")]
    public void AnInitOnlyPropertyWrittenInConstruction_IsAdmitted(string form)
    {
        var owner = HandBuiltModel.Class(form == "stamped" ? "Stamped" : "Jar");
        var size = Property(owner, form == "stamped" ? "Serial" : "Size", getter: true, auto: true, setter: new PropertyAccessor { IsInit = true });
        var spare = Property(owner, "Spare", getter: true, auto: true, setter: new PropertyAccessor { IsInit = true }, optional: true);
        var twice = Property(owner, "Twice", getter: true, auto: false, setter: new PropertyAccessor { IsInit = true });
        var derived = HandBuiltModel.Class("Crate", owner);
        var depth = Property(derived, "Depth", getter: true, auto: false, setter: new PropertyAccessor { IsInit = true });
        var target = form == "derived crate" ? derived : owner;
        Property[] assignments = form switch
        {
            "jar with size and spare" => [size, spare],
            "jar with computed init" => [twice],
            "derived crate" => [depth, size],
            _ => [size],
        };
        var creation = Create(target, assignments);
        Expression initializer = form == "initializer inside lambda"
            ? new LambdaExpression(HandBuiltModel.Node(), [], creation, null, false, h.Built.Interner.GetOrCreateFunctionType([], owner))
            : creation;
        Check(HandBuiltModel.Block(Need(initializer, initializer.Type)));

        if(form == "jar with computed init")
        {
            CheckInitBody(owner, twice, new PropertyReferenceExpression(HandBuiltModel.Node(), size),
                Access(new ThisExpression(HandBuiltModel.Node(), owner), spare));
        }
        else if(form == "derived crate")
        {
            CheckInitBody(derived, depth, new PropertyReferenceExpression(HandBuiltModel.Node(), size));
            var writes = HandBuiltModel.Block(
                Evaluate(Assign(Access(new ThisExpression(HandBuiltModel.Node(), derived), size), h.Literal(20L))),
                Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), size), h.Literal(21L))));
            Check(writes, derived, new Constructor("Crate", derived, [], default) { DeclaringType = derived, Body = writes });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitOnlyPropertyReadAfterConstruction_IsAdmitted(bool pattern)
    {
        var owner = HandBuiltModel.Class(pattern ? "Jar" : "Stamped");
        var property = Property(owner, pattern ? "Size" : "Serial", true, true, new PropertyAccessor { IsInit = true });
        var instance = Local(owner);
        Expression use = pattern ? Match(instance, property) : Access(instance, property);
        Check(HandBuiltModel.Block(Give(instance, pattern ? Create(owner) : Create(owner, property)), Need(use, use.Type)));
    }

    [Fact]
    public void APrivateSetterUsedInsideItsTypeAndANestedOne_IsAdmitted()
    {
        var owner = HandBuiltModel.Class("Counter");
        var helper = new ClassType("Helper", "Probe", new Scope(null), owner, null);
        owner.NestedTypes.Add(helper);
        var property = Property(owner, "Count", true, true, new PropertyAccessor { Accessibility = Accessibility.Private });
        var indexer = new Indexer(h.Int, [new Parameter("slot", h.Int)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor { Accessibility = Accessibility.Private },
        };
        IndexExpression at(Expression receiver, long index)
        {
            return new(HandBuiltModel.Node(), receiver, h.Literal(index), h.Int) { Indexer = indexer };
        }

        ExpressionStatement increment(Expression target, Expression read, long delta)
        {
            return Evaluate(Assign(target, h.Binary(read, BinaryOperatorKind.Add, h.Literal(delta), h.Int)));
        }

        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, owner);
        var later = new LambdaExpression(node, [], null, HandBuiltModel.Block(
            Evaluate(Assign(new PropertyReferenceExpression(node, property), h.Literal(5L))),
            new ReturnStatement(new PropertyReferenceExpression(node, property), h.Int)),
            false, h.Built.Interner.GetOrCreateFunctionType([], h.Int));
        Check(HandBuiltModel.Block(increment(new PropertyReferenceExpression(node, property), new PropertyReferenceExpression(node, property), 1L),
            increment(Access(self, property), Access(self, property), 1L), increment(at(self, 0L), at(self, 0L), 1L), Need(later, later.Type)), owner);
        var made = Local(owner, "made");
        Check(HandBuiltModel.Block(Give(made, Create(owner, property)),
            increment(Access(made, property), Access(Read(made.Local), property), 1L), Evaluate(Assign(at(made, 1L), h.Literal(2L)))), owner);
        var counter = Local(owner, "counter");
        Check(HandBuiltModel.Block(increment(Access(counter, property), Access(Read(counter.Local), property), 100L),
            Evaluate(Assign(at(counter, 2L), h.Literal(3L)))), helper);
    }

    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    [InlineData("pattern")]
    public void APublicReadThroughAPrivateSetter_IsAdmitted(string form)
    {
        var slot = new Slot(h, form == "indexer", getter: true, setter: true, privateSetter: true);
        if(form == "pattern")
        {
            Check(HandBuiltModel.Block(Need(Match(Local(slot.Owner), slot.Property), h.Bool)));
        }
        else
        {
            Check(HandBuiltModel.Block(Need(slot.Access(), h.Int)));
        }
    }

    [Fact]
    public void AnOrdinaryFieldReadOrWriteDoesNotRequireAccessors()
    {
        var owner = HandBuiltModel.Class("ReadWrite");
        var field = new Field("stored", h.Int, default, DeclarationFragments.Public) { DeclaringType = owner };
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var write = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var sum = h.Binary(read, BinaryOperatorKind.Add, h.Literal(1L), h.Int);

        Check(HandBuiltModel.Block(Evaluate(Assign(write, sum))), owner);
    }

    private void Check(Block body, MistType? owner = null, object? member = null)
    {
        Assert.Empty(h.Built.Analyze(new AccessorAnalyzer(), body, owner: owner, member: member));
    }

    private void CheckInitBody(ClassType owner, Property accessor, params Expression[] targets)
    {
        var writes = HandBuiltModel.Block([.. targets.Select(target => Evaluate(Assign(target, h.Literal(1L))))]);
        var member = new Property(accessor.Name, accessor.Type, accessor.Modifiers)
        {
            DeclaringType = owner,
            Getter = accessor.Getter,
            Setter = new PropertyAccessor { IsInit = true, Body = writes },
        };
        Check(writes, owner, member);
    }

    private Property Property(ClassType owner, string name, bool getter, bool auto, PropertyAccessor? setter = null, bool optional = false)
    {
        var type = optional ? h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]) : h.Int;
        return new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = getter ? new PropertyAccessor { IsAuto = auto } : null,
            Setter = setter,
        };
    }

    private NewExpression Create(ClassType type, params Property[] writes)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [.. writes.Select(property =>
            new ObjectInitializerAssignment(HandBuiltModel.Node(), property.Name, h.Literal(2L), property.Type,
                member: new PropertyResult(property, property.DeclaringType!, [])))], []);
    }

    private IsPatternExpression Match(Expression value, Property property)
    {
        var pattern = new PropertyPattern(HandBuiltModel.Node(), value.Type,
            [new PropertySubpattern(HandBuiltModel.Node(), property.Name, h.Compare(property.Type, ComparisonKind.Equal, 0L),
                property.Type, new PropertyResult(property, property.DeclaringType!, []))]);
        return new IsPatternExpression(HandBuiltModel.Node(), value, pattern, h.Bool);
    }

    private static MemberAccessExpression Access(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type,
            member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private sealed class Slot
    {
        private readonly HandBuiltRefinements h;
        private readonly bool index;
        private readonly Indexer indexer;

        public Slot(HandBuiltRefinements h, bool index, bool getter, bool setter, bool optional = false, bool privateSetter = false)
        {
            this.h = h;
            this.index = index;
            Owner = HandBuiltModel.Class("Shelf");
            var type = optional ? h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]) : h.Int;
            var get = getter ? new PropertyAccessor() : null;
            var set = setter ? new PropertyAccessor { Accessibility = privateSetter ? Accessibility.Private : Accessibility.Public } : null;
            Property = new Property("Slot", type, DeclarationFragments.Public) { DeclaringType = Owner, Getter = get, Setter = set };
            indexer = new Indexer(type, [new Parameter("key", optional ? h.String : h.Int)], DeclarationFragments.Public)
            {
                DeclaringType = Owner,
                Getter = get,
                Setter = set,
            };
        }

        public ClassType Owner { get; }

        public Property Property { get; }

        public Expression Access()
        {
            var receiver = Local(Owner);
            var key = indexer.ParametersList[0].Type;
            return index
                ? new IndexExpression(HandBuiltModel.Node(), receiver, key == h.String ? h.Literal("k") : h.Literal(1L), indexer.Type)
                { Indexer = indexer, ParameterType = key }
                : AccessorDecisionTests.Access(receiver, Property);
        }
    }
}