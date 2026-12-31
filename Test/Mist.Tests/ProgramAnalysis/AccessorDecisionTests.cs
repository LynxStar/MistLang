using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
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
        Check(HandBuiltModel.Block(Evaluate(Assign(slot.Access(), h.Literal(4))), Need(slot.Access(), h.Int)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AReadWriteSlot_IsReadAndWrittenByOneStatement(bool index, bool coalescing)
    {
        var slot = new Slot(h, index, getter: true, setter: true, optional: coalescing);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), slot.Access(2),
            coalescing ? h.Literal(5) : h.Binary(slot.Access(2), BinaryOperatorKind.Add, h.Literal(10), h.Int), h.Int, coalescing);
        Check(HandBuiltModel.Block(Evaluate(assignment)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlot_IsUsedInTheDirectionItsAccessorAdmits(bool read)
    {
        var slot = new Slot(h, index: true, getter: read, setter: !read);
        Check(HandBuiltModel.Block(read ? Need(slot.Access(0), h.Int) : Evaluate(Assign(slot.Access(0), h.Literal(1)))));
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
            Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), count), h.Literal(3))),
            Evaluate(Assign(Access(new ThisExpression(HandBuiltModel.Node(), owner), count), h.Literal(4))));
        var statics = HandBuiltModel.Block(
            Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), made), h.Literal(1))));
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
        var sized = Assert.IsType<ConstructedType>(h.Sequence(length: 1));
        var erased = h.Built.Interner.GetOrCreateConstructedType(sized.Definition,
            [h.Int, h.Built.Interner.GetOrCreateUnknownValue(h.Int)]);
        var cells = Local(erased, "cells");
        var values = new ArrayLiteralExpression(HandBuiltModel.Node(), h.Int, [h.Literal(1)], sized);
        var access = new IndexExpression(HandBuiltModel.Node(), Read(cells.Local), h.Literal(0), h.Int);
        Check(HandBuiltModel.Block(Give(cells, values), Evaluate(Assign(access, h.Literal(2)))));
    }

    [Theory]
    [InlineData("jar")]
    [InlineData("crate")]
    public void AnInstanceConstructorCanWriteItsInitProperties(string name)
    {
        var jar = HandBuiltModel.Class("Jar");
        var size = Property(jar, "Size", getter: true, auto: true, setter: new PropertyAccessor { IsInit = true, IsAuto = true });
        var node = HandBuiltModel.Node();
        var bareSize = new PropertyReferenceExpression(node, size);
        var derived = name == "crate";
        var owner = derived ? HandBuiltModel.Class("Crate", jar) : jar;
        var explicitSize = Access(new ThisExpression(node, owner), size);
        Block body;
        if(derived)
        {
            body = HandBuiltModel.Block(
                Evaluate(Assign(explicitSize, h.Literal(20))),
                Evaluate(Assign(bareSize, h.Literal(21))));
        }
        else
        {
            var spare = Property(jar, "Spare", getter: true, auto: true, setter: new PropertyAccessor { IsInit = true, IsAuto = true }, optional: true);
            var coalescing = new AssignmentExpression(node, new PropertyReferenceExpression(node, spare), h.Literal(1), h.Int, isCoalescing: true);
            body = HandBuiltModel.Block(
                Evaluate(Assign(bareSize, h.Literal(3))),
                Evaluate(Assign(explicitSize, h.Literal(4))),
                Evaluate(coalescing));
        }

        var constructor = new Constructor(owner.Name, owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };
        Check(body, owner, constructor);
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
        (Property, int)[] assignments = form switch
        {
            "jar with size and spare" => [(size, 1), (spare, 2)],
            "jar with computed init" => [(twice, 8)],
            "derived crate" => [(depth, 2), (size, 3)],
            "initializer inside lambda" => [(size, 5)],
            _ => [(size, 2)],
        };
        var creation = Create(target, assignments);
        Expression initializer = form == "initializer inside lambda"
            ? new LambdaExpression(HandBuiltModel.Node(), [], creation, null, false, h.Built.Interner.GetOrCreateFunctionType([], owner))
            : creation;
        Check(HandBuiltModel.Block(Need(initializer, initializer.Type)));

        if(form == "jar with computed init")
        {
            var value = new LocalVariable("value", h.Int);
            var half = h.Binary(Read(value), BinaryOperatorKind.Divide, h.Literal(2), h.Int);
            CheckInitBody(owner, twice, HandBuiltModel.Block(
                Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), size), half)),
                Evaluate(Assign(Access(new ThisExpression(HandBuiltModel.Node(), owner), spare), Read(value)))));
        }
        else if(form == "derived crate")
        {
            CheckInitBody(derived, depth, HandBuiltModel.Block(
                Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), size), Local(h.Int, "value")))));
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
        Expression use = pattern ? Match(instance, property, 3) : Access(instance, property);
        Check(HandBuiltModel.Block(Give(instance, pattern ? Create(owner) : Create(owner, (property, 2))), Need(use, use.Type)));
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
        IndexExpression at(Expression receiver, int index)
        {
            return new(HandBuiltModel.Node(), receiver, h.Literal(index), h.Int) { Indexer = indexer, ParameterType = h.Int };
        }

        ExpressionStatement increment(Expression target, Expression read, int delta)
        {
            return Evaluate(Assign(target, h.Binary(read, BinaryOperatorKind.Add, h.Literal(delta), h.Int)));
        }

        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, owner);
        var later = new LambdaExpression(node, [], null, HandBuiltModel.Block(
            Evaluate(Assign(new PropertyReferenceExpression(node, property), h.Literal(5))),
            new ReturnStatement(new PropertyReferenceExpression(node, property), h.Int)),
            false, h.Built.Interner.GetOrCreateFunctionType([], h.Int));
        Check(HandBuiltModel.Block(increment(new PropertyReferenceExpression(node, property), new PropertyReferenceExpression(node, property), 1),
            increment(Access(self, property), Access(self, property), 1), increment(at(self, 0), at(self, 0), 1), Need(later, later.Type)), owner);
        var made = Local(owner, "made");
        Check(HandBuiltModel.Block(Give(made, Create(owner, (property, 40))),
            increment(Access(made, property), Access(Read(made.Local), property), 1), Evaluate(Assign(at(made, 1), h.Literal(2))),
            new ReturnStatement(Read(made.Local), owner)), owner);
        var counter = Local(owner, "counter");
        Check(HandBuiltModel.Block(increment(Access(counter, property), Access(Read(counter.Local), property), 100),
            Evaluate(Assign(at(counter, 2), h.Literal(3)))), helper);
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
            Check(HandBuiltModel.Block(Need(Match(slot.Receiver, slot.Property, 0), h.Bool)));
        }
        else
        {
            Check(HandBuiltModel.Block(Need(slot.Access(2), h.Int)));
        }
    }

    [Fact]
    public void AnOrdinaryFieldReadOrWriteDoesNotRequireAccessors()
    {
        var owner = HandBuiltModel.Class("ReadWrite");
        var field = new Field("stored", h.Int, default, DeclarationFragments.Public) { DeclaringType = owner };
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var write = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var sum = h.Binary(read, BinaryOperatorKind.Add, h.Literal(1), h.Int);

        Check(HandBuiltModel.Block(Evaluate(Assign(write, sum))), owner);
    }

    private void Check(Block body, MistType? owner = null, object? member = null)
    {
        Assert.Empty(h.Built.Analyze(new AccessorAnalyzer(), body, owner: owner, member: member));
    }

    private void CheckInitBody(ClassType owner, Property accessor, Block writes)
    {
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

    private NewExpression Create(ClassType type, params (Property Property, int Value)[] writes)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [.. writes.Select(write =>
            new ObjectInitializerAssignment(HandBuiltModel.Node(), write.Property.Name, h.Literal(write.Value), write.Property.Type,
                member: new PropertyResult(write.Property, write.Property.DeclaringType!, [])))], []);
    }

    private IsPatternExpression Match(Expression value, Property property, int constant)
    {
        var pattern = new PropertyPattern(HandBuiltModel.Node(), value.Type,
            [new PropertySubpattern(HandBuiltModel.Node(), property.Name, h.Compare(property.Type, ComparisonKind.Equal, constant),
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
        private readonly LocalVariable storage;

        public Slot(HandBuiltRefinements h, bool index, bool getter, bool setter, bool optional = false, bool privateSetter = false)
        {
            this.h = h;
            this.index = index;
            var owner = HandBuiltModel.Class(privateSetter ? "Counter" : !getter ? "SetOnly" : !setter ? "GetOnly" : "ReadWrite");
            storage = new LocalVariable(privateSetter ? "counter" : !getter ? "setOnly" : !setter ? "getOnly" : "rw", owner);
            var type = optional ? h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]) : h.Int;
            var get = getter ? new PropertyAccessor() : null;
            var set = setter ? new PropertyAccessor { Accessibility = privateSetter ? Accessibility.Private : Accessibility.Public } : null;
            Property = new Property(privateSetter ? "Count" : optional ? "Spare" : "Level", type, DeclarationFragments.Public)
            { DeclaringType = owner, Getter = get, Setter = set };
            indexer = new Indexer(type, [new Parameter("key", optional ? h.String : h.Int)], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = get,
                Setter = set,
            };
        }

        public LocalReferenceExpression Receiver => Read(storage);

        public Property Property { get; }

        public Expression Access(int position = 1)
        {
            var key = indexer.ParametersList[0].Type;
            return index
                ? new IndexExpression(HandBuiltModel.Node(), Receiver, key == h.String ? h.Literal("k") : h.Literal(position), indexer.Type)
                { Indexer = indexer, ParameterType = key }
                : AccessorDecisionTests.Access(Receiver, Property);
        }
    }
}