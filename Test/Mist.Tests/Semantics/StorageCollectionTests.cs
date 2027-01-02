using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StorageCollectionTests
{
    private readonly StorageStepLog log = new();

    private readonly ClassType owner = HandBuiltModel.Class("Owner");

    private readonly ClassType slot = HandBuiltModel.Class("Slot");

    private readonly ClassType value = HandBuiltModel.Class("Value");

    [Theory]
    [InlineData("plain", "P store", "")]
    [InlineData("coalescing", "P store", "P read")]
    [InlineData("compound", "P store", "P read")]
    [InlineData("spread", "P store", "P read")]
    public void AWrittenTargetIsReadOnlyWhereItsUpdateReadsIt(string form, string write, string read)
    {
        var target = new PropertyReferenceExpression(Node(), Property("P", owner));
        Expression written = form == "spread" ? new SpreadExpression(Node(), target, slot) : target;
        Expression update = form == "compound" ? Compound(written, null) : new AssignmentExpression(Node(), written, Local(value), slot, form == "coalescing");

        object[] nodes = form == "spread" ? [update, written, target] : [update, target];

        Assert.Equal([write, .. Steps(read)], Visit(nodes));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("property")]
    [InlineData("index")]
    [InlineData("extension")]
    public void OnlyTheAssignedOccurrenceOfAnAccessIsNotRead(string form)
    {
        var property = Property("P", owner);
        log.Extensions.Add(Block(property, null));
        Expression access()
        {
            return form switch
            {
                "member" => Access(Local(owner), property),
                "property" => new PropertyReferenceExpression(Node(), property),
                "index" => Index(new Indexer(slot, [], new MemberModifiers()) { DeclaringType = owner }),
                _ => new ExtensionPropertyAccessExpression(Node(), Local(owner), property, "Carrier", slot),
            };
        }

        var target = access();
        var assignment = new AssignmentExpression(Node(), target, Local(value), slot);
        var member = form == "index" ? "[]" : "P";

        Assert.Equal([$"{member} store", $"{member} read"], Visit(assignment, target, access()));
        Assert.Equal([$"{member} read"], Visit(target));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("backing")]
    [InlineData("reached field")]
    [InlineData("element")]
    public void AStoreWithoutAnAccessorMentionsTheTargetsTypeAndItsReadNothing(string form)
    {
        var declared = new Field("F", value, OwnershipKind.Unrestricted, new MemberModifiers());
        Expression target = form switch
        {
            "field" => new FieldReferenceExpression(Node(), declared, slot),
            "backing" => new BackingFieldReferenceExpression(Node(), new Property("P", slot, new MemberModifiers())),
            "reached field" => new MemberAccessExpression(Node(), Local(owner), "F", slot, member: new FieldResult(declared, owner, [])),
            _ => Index(null),
        };

        Assert.Equal(["mentions Slot"], Visit(new AssignmentExpression(Node(), target, Local(value), value), target));
        Assert.Empty(Visit(target));
    }

    [Fact]
    public void ALocalOrAnUnresolvedMemberIsNeitherReadNorWritten()
    {
        Expression local = Local(slot);
        var unresolved = new MemberAccessExpression(Node(), Local(owner), "Missing", slot);

        Assert.Empty(Visit(new AssignmentExpression(Node(), local, Local(value), slot), local));
        Assert.Empty(Visit(new AssignmentExpression(Node(), unresolved, Local(value), slot), unresolved, HandBuiltModel.Block()));
    }

    [Theory]
    [InlineData("property", "", "mentions Value")]
    [InlineData("member", "", "mentions Value")]
    [InlineData("index", "mentions First,mentions Second,mentions First", "mentions First,mentions Second,mentions First,mentions Value")]
    [InlineData("foreign index", "mentions First,mentions Second,mentions First", "mentions First,mentions Second,mentions First,mentions Value")]
    [InlineData("extension", "mentions Owner", "mentions Owner,mentions Value")]
    public void AnAccessorWithoutAClosingMentionsWhatIsPassedToIt(string form, string read, string write)
    {
        var property = Property("P", declaring: null);
        var first = HandBuiltModel.Class("First");
        var passed = new Expression[] { Local(first), Local(HandBuiltModel.Class("Second")), Local(first) };
        Expression access = form switch
        {
            "property" => new PropertyReferenceExpression(Node(), property),
            "member" => Access(Local(owner), property),
            "extension" => new ExtensionPropertyAccessExpression(Node(), Local(owner), property, "Carrier", slot),
            _ => Index(new Indexer(slot, [], new MemberModifiers()) { DeclaringType = form == "index" ? null : HandBuiltModel.Class("Other") }, passed),
        };

        Assert.Equal(Steps(read), Visit(access));
        Assert.Equal(Steps(write), Visit(new AssignmentExpression(Node(), access, Local(value), slot)));
    }

    [Theory]
    [InlineData("instance", false, "closed")]
    [InlineData("static", false, "closed")]
    [InlineData("instance", true, "present")]
    [InlineData("definition", false, "none")]
    [InlineData("dependent static", false, "none")]
    public void AReachedPropertyIsClosedByTheUnwrappedReceiverAndItsPath(string receiver, bool isConditional, string expected)
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        var closed = new ConstructedType(box, [slot]);
        var present = new ConstructedType(box, [slot]);
        log.Present = present;
        var step = new ConstructedType(owner, [value]);
        Expression held = receiver switch
        {
            "static" => new TypeReferenceExpression(Node(), HandBuiltModel.Refined(closed)),
            "dependent static" => new TypeReferenceExpression(Node(), new TypeParameter("N", 0, new Scope(null), null) { Domain = closed, IsDependent = true }),
            "definition" => Local(box),
            _ => Local(HandBuiltModel.Refined(closed)),
        };

        _ = Visit(Access(held, Property("P", owner), isConditional, step));

        Assert.Same(expected switch { "closed" => closed, "present" => present, _ => null }, log.Receiver);
        Assert.Same(step, Assert.Single(log.Path!));
    }

    [Fact]
    public void ABarePropertyHasNoReceiverAndKeepsItsPath()
    {
        var step = new ConstructedType(owner, [value]);

        _ = Visit(new PropertyReferenceExpression(Node(), Property("P", owner)) { BaseConstructions = [step] });

        Assert.Null(log.Receiver);
        Assert.Same(step, Assert.Single(log.Path!));
    }

    [Theory]
    [InlineData("binary", "operator(Slot Value)")]
    [InlineData("unary", "operator(Slot)")]
    [InlineData("implicit", "operator(Slot Owner)")]
    [InlineData("cast", "operator(Slot Owner)")]
    [InlineData("compound", "P store,operator(Slot Value)")]
    public void ADeclaredOperatorIsReadWithItsOperandsAndAConversionWithItsTarget(string form, string expected)
    {
        var applied = new Operator(OperatorKind.Plus, value, [], new MemberModifiers());
        var conversion = HandBuiltModel.Conversion(owner, slot, value);
        var function = new ConversionFunction(conversion, slot, value);
        var target = new PropertyReferenceExpression(Node(), Property("P", owner));
        Expression operation = form switch
        {
            "binary" => new BinaryExpression(Node(), Local(slot), BinaryOperatorKind.Add, Local(value), owner) { Operator = applied },
            "unary" => new UnaryExpression(Node(), default, Local(slot), owner) { Operator = applied },
            "implicit" => new ImplicitConversionExpression(Node(), Local(slot), owner, [function]),
            "cast" => new CastExpression(Node(), Local(slot), owner, [function], value),
            _ => Compound(target, applied),
        };

        Assert.Equal(Steps(expected), Visit(operation));
        Assert.Same(form is "implicit" or "cast" ? conversion : applied, log.Dispatched);
    }

    [Fact]
    public void ACompoundAssignmentStoresItsTargetsTypeAndNotItsValues()
    {
        Assert.Equal(["mentions Slot"], Visit(Compound(new PropertyReferenceExpression(Node(), Property("P", declaring: null)), null)));
    }

    [Fact]
    public void AnOperationWithoutADeclaredOperatorReadsNothing()
    {
        Assert.Empty(Visit(
            new BinaryExpression(Node(), Local(slot), BinaryOperatorKind.Add, Local(value), owner),
            new UnaryExpression(Node(), default, Local(slot), owner),
            new ImplicitConversionExpression(Node(), Local(slot), owner, []),
            new CastExpression(Node(), Local(slot), owner, [], value),
            Compound(Local(slot), null)));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("default")]
    [InlineData("enumeration")]
    public void ANodeWithItsOwnRoutineIsHandedToItOnce(string routine)
    {
        object node = routine switch
        {
            "call" => new InvocationExpression(Node(), Local(owner), [], slot, method: null, parameterTypes: null),
            "construction" => new NewExpression(Node(), slot, [], null, [], null),
            "default" => new DefaultExpression(Node(), slot),
            _ => new ForEachStatement(new LocalVariable("item", slot), Local(owner), HandBuiltModel.Block()),
        };

        Assert.Equal([routine], Visit(node));
        Assert.Same(routine == "default" ? slot : node, log.Dispatched);
    }

    [Fact]
    public void ExtensionBlocksAreGatheredOnceWhenAnExtensionPropertyIsFirstReached()
    {
        var property = Property("P", declaring: null);
        var accesses = new StorageAccesses(log, StorageNodes.Instance);
        log.Extensions.Add(Block(property, null));

        accesses.Accessor(property, false, null, [], [], log);
        Assert.Equal(0, log.BlockReads);

        accesses.ExtensionAccessor(property, false, owner, [], log);
        accesses.ExtensionAccessor(Property("P", declaring: null), true, owner, [value], log);

        Assert.Equal(1, log.BlockReads);
        Assert.Equal(["P read", "mentions Owner", "mentions Value"], log.Steps);
    }

    [Theory]
    [InlineData(false, false, "mentions Owner,mentions Value")]
    [InlineData(false, true, "mentions Owner,mentions Value")]
    [InlineData(true, false, "mentions Owner,mentions Value")]
    [InlineData(true, true, "closes last,P store")]
    public void AGenericBlockClosesAnAccessorOnlyWhereItsReceiverUnifies(bool isResolved, bool unifies, string expected)
    {
        var property = Property("P", declaring: null);
        var arguments = new IMistType[] { slot };
        log.Unified = unifies ? arguments : null;
        log.Extensions.Add(Block(property, null));
        log.Extensions.Add(Block(property, isResolved ? slot : null, "last", "T"));

        new StorageAccesses(log, StorageNodes.Instance).ExtensionAccessor(property, true, owner, [value], log);

        Assert.Equal(Steps(expected), log.Steps);
        Assert.Same(isResolved && unifies ? arguments : null, log.BlockArguments);
    }

    private static ExtensionBlock Block(Property property, IMistType? receiver, string name = "first", params string[] parameters)
    {
        var block = new ExtensionBlock(name, "Probe", new Scope(null), null) { ResolvedReceiverType = receiver };
        block.PropertiesList.Add(property);
        block.TypeParametersList.AddRange(parameters.Select((parameter, index) => new TypeParameter(parameter, index, block.Scope, null)));
        return block;
    }

    private IReadOnlyList<string> Visit(params object[] nodes)
    {
        log.Steps.Clear();
        var collection = new StorageCollection(new StorageAccesses(log, StorageNodes.Instance), StorageNodes.Instance, log, log);

        foreach(var node in nodes)
        {
            collection.Visit(node);
        }

        return [.. log.Steps];
    }

    private CompoundAssignmentExpression Compound(Expression target, Operator? applied)
    {
        return new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, Local(value), owner, applied, IncrementForm.None);
    }

    private IndexExpression Index(Indexer? indexer, params Expression[] arguments)
    {
        return new IndexExpression(Node(), Local(owner), arguments, slot) { Indexer = indexer };
    }

    private MemberAccessExpression Access(Expression receiver, Property property, bool isConditional = false, params ConstructedType[] path)
    {
        return new MemberAccessExpression(Node(), receiver, property.Name, slot, isConditional: isConditional, member: new PropertyResult(property, owner, path));
    }

    private Property Property(string name, MemberType? declaring)
    {
        return new Property(name, slot, new MemberModifiers()) { DeclaringType = declaring };
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("local", type));
    }

    private static string[] Steps(string written)
    {
        return written.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    private static SyntaxNode Node()
    {
        return HandBuiltModel.Node();
    }
}