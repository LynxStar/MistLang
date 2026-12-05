using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedValueStoreTests
{
    [Theory]
    [InlineData("initializer", false)]
    [InlineData("member", false)]
    [InlineData("direct", false)]
    [InlineData("static", false)]
    [InlineData("coalescing", false)]
    [InlineData("direct-coalescing", false)]
    [InlineData("initializer", true)]
    [InlineData("member", true)]
    [InlineData("coalescing", true)]
    public void AnOwnedBindingCannotEscapeIntoANonOwningField(string store, bool inferred)
    {
        var f = new Stores();
        var local = new LocalVariable("value", f.Item) { Ownership = inferred ? OwnershipKind.Unrestricted : OwnershipKind.Owned, InfersOwnership = inferred };
        var value = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(f.Item)), f.Store(store, value));
        var context = f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, [f.Holder]);
        Assert.Equal(Holder.Owner, OwnershipResults.Of(context).Locals.Of(local));

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("value", diagnostic.Message);
        Assert.Contains("Value", diagnostic.Message);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void ARejectedStoreDoesNotMakeALaterOwnedMoveLookShared(string store)
    {
        var f = new Stores();
        var local = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned };
        var moved = new LocalVariable("moved", f.Item) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(f.Item)),
            f.Store(store, new LocalReferenceExpression(HandBuiltModel.Node(37), local)),
            new LocalDeclarationStatement(moved, new LocalReferenceExpression(HandBuiltModel.Node(73), local)));

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwnedFieldCannotEscapeIntoANonOwningField(string store)
    {
        var f = new Stores(owning: true);
        var local = new LocalVariable("owner", f.Holder) { Ownership = OwnershipKind.Owned };
        var value = f.Access(new LocalReferenceExpression(HandBuiltModel.Node(), local), f.Field, 37);
        var target = new Stores(type: f.Item);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(f.Holder)), target.Store(store, value));

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer", false)]
    [InlineData("member", false)]
    [InlineData("initializer", true)]
    [InlineData("member", true)]
    [InlineData("coalescing", false)]
    [InlineData("coalescing", true)]
    public void AnOwnedFieldOfThisCannotEscapeIntoANonOwningField(string store, bool explicitThis)
    {
        var f = new Stores(owning: true);
        Expression value = explicitThis
            ? f.Access(new ThisExpression(HandBuiltModel.Node(), f.Holder), f.Field, 37)
            : new FieldReferenceExpression(HandBuiltModel.Node(37), f.Field);
        var target = new Stores(type: f.Item);
        var body = HandBuiltModel.Block(target.Store(store, value));

        var diagnostic = Assert.Single(f.Analyze(body, f.Holder, ThisTier.Borrowed));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer", false)]
    [InlineData("member", false)]
    [InlineData("coalescing", false)]
    [InlineData("initializer", true)]
    [InlineData("member", true)]
    [InlineData("coalescing", true)]
    public void AnOwnedFieldNestedUnderThisCannotEscapeIntoANonOwningField(string store, bool explicitThis)
    {
        var (owner, middle) = Nested();
        var target = new Stores(type: middle.Item);
        var body = HandBuiltModel.Block(target.Store(store, middle.Access(Receiver(owner, explicitThis), middle.Field, 37)));

        var diagnostic = Assert.Single(target.Analyze(body, owner.Holder, ThisTier.Borrowed));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("Value.Value", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwnedReceiverCannotEscapeIntoANonOwningField(string store)
    {
        var f = new Stores();
        var body = HandBuiltModel.Block(f.Store(store, new ThisExpression(HandBuiltModel.Node(37), f.Item)));

        var diagnostic = Assert.Single(f.Analyze(body, (ClassType)f.Item, ThisTier.Owned));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("'this'", diagnostic.Message);
        Assert.Contains("'Value'", diagnostic.Message);
    }

    [Theory]
    [InlineData("initializer", "ordinary")]
    [InlineData("member", "ordinary")]
    [InlineData("initializer", "struct")]
    [InlineData("member", "struct")]
    [InlineData("initializer", "owning")]
    [InlineData("member", "owning")]
    public void AReceiverThatLeavesNoOwnedAliasIsAdmitted(string store, string receiver)
    {
        var type = receiver switch
        {
            "struct" => (IMistType)HandBuiltModel.Struct("Point"),
            "ordinary" => HandBuiltModel.Class("Ordinary"),
            _ => HandBuiltModel.OwnedClass("Item"),
        };
        var f = new Stores(owning: receiver == "owning", type: type);
        var body = HandBuiltModel.Block(f.Store(store, new ThisExpression(HandBuiltModel.Node(37), f.Item)));

        Assert.Empty(f.Analyze(body, f.Item as ClassType, receiver == "ordinary" ? null : ThisTier.Owned));
    }

    [Theory]
    [InlineData("qualified", false)]
    [InlineData("qualified", true)]
    [InlineData("chained", false)]
    [InlineData("chained", true)]
    [InlineData("implicit-this", false)]
    public void ARefAliasOfOrdinaryStorageRefusesAnOwnedValueWithoutConsumingIt(string destination, bool coalescing)
    {
        var f = new Stores();
        var holder = new LocalVariable("holder", f.Holder);
        var value = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned };
        var moved = new LocalVariable("moved", f.Item) { Ownership = OwnershipKind.Owned };
        var location = f.Field;
        if(coalescing)
        {
            location = new Field("Optional", new UnionType([f.Field.Type, f.Model.Type("Void")]), OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
            f.Holder.FieldsList.Add(location);
        }

        var alias = new LocalVariable("alias", location.Type) { IsRef = true };
        var second = new LocalVariable("second", location.Type) { IsRef = true };
        var read = new LocalReferenceExpression(HandBuiltModel.Node(37), value);
        Expression field = destination == "implicit-this"
            ? new FieldReferenceExpression(HandBuiltModel.Node(), location)
            : f.Access(new LocalReferenceExpression(HandBuiltModel.Node(), holder), location);
        Statement[] receiver = destination == "implicit-this" ? [] : [new LocalDeclarationStatement(holder, Stores.Fresh(f.Holder))];
        Statement[] intermediate = destination == "chained" ? [new LocalDeclarationStatement(second, new LocalReferenceExpression(HandBuiltModel.Node(), alias))] : [];
        var body = HandBuiltModel.Block([
            .. receiver,
            new LocalDeclarationStatement(value, Stores.Fresh(f.Item)),
            new LocalDeclarationStatement(alias, field),
            .. intermediate,
            Stores.Write(destination == "chained" ? second : alias, read, coalescing),
            new LocalDeclarationStatement(moved, new LocalReferenceExpression(HandBuiltModel.Node(73), value)),
        ]);

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains($"non-owning field '{location.Name}'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleStoreReportsTheOwnedElementRefusedByAnOrdinaryRefAlias(bool call)
    {
        var f = new Stores();
        var alias = new LocalVariable("alias", f.Field.Type) { IsRef = true };
        var owner = new LocalVariable("owner", f.Item) { Ownership = OwnershipKind.Owned };
        var holder = new LocalVariable("holder", f.Holder);
        var sourceType = OwnedSlotFragments.Tuple(f.Item, f.Item);
        var targetType = OwnedSlotFragments.Tuple(alias.Type, owner.Type);
        var targets = OwnedSlotFragments.Literal(targetType, OwnedSlotFragments.Ref(alias), OwnedSlotFragments.Ref(owner));
        var make = OwnedSlotFragments.Static("Make", sourceType);
        var source = HandBuiltModel.Node(37);
        Expression values = call
            ? new InvocationExpression(source, new MethodReferenceExpression(source, make), [], sourceType, make, [])
            : OwnedSlotFragments.Literal(sourceType, new NewExpression(source, f.Item, [], null, [], []), Stores.Fresh(f.Item));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), targets, values, targetType);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(holder, Stores.Fresh(f.Holder)),
            new LocalDeclarationStatement(alias, f.Access(OwnedSlotFragments.Ref(holder), f.Field)),
            new LocalDeclarationStatement(owner, Stores.Fresh(f.Item)), new ExpressionStatement(assignment));

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteToAnOwningLocalIsAdmitted(bool coalescing)
    {
        var f = new Stores(owning: true);
        var source = new LocalVariable("source", f.Item) { Ownership = OwnershipKind.Owned };
        var target = new LocalVariable("target", f.Item) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(source, Stores.Fresh(f.Item)),
            new LocalDeclarationStatement(target, Stores.Fresh(f.Item)),
            Stores.Write(target, new LocalReferenceExpression(HandBuiltModel.Node(37), source), coalescing));

        Assert.Empty(f.Analyze(body));
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwningFieldTakesTheValueAndMakesALaterReadFail(string store)
    {
        var f = new Stores(owning: true);
        var local = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned };
        var value = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        var later = new LocalReferenceExpression(HandBuiltModel.Node(73), local);
        var declaration = new LocalDeclarationStatement(local, Stores.Fresh(f.Item));
        var stored = f.Store(store, value);

        var inspect = new Method("Inspect", f.Model.Type("Void"),
            [new Parameter("value", f.Item, LendFragments.Tier("readonly ref"))], new MemberModifiers { IsStatic = true });
        var read = new ExpressionStatement(LendFragments.Call(inspect, null, 0, later));

        Assert.Empty(f.Analyze(HandBuiltModel.Block(declaration, stored)));
        var diagnostic = Assert.Single(f.Analyze(HandBuiltModel.Block(declaration, stored, read)));
        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(73, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer", "fresh")]
    [InlineData("member", "fresh")]
    [InlineData("initializer", "shared")]
    [InlineData("member", "shared")]
    [InlineData("initializer", "immutable")]
    [InlineData("member", "immutable")]
    [InlineData("initializer", "immutable-erased")]
    [InlineData("member", "immutable-erased")]
    [InlineData("initializer", "struct")]
    [InlineData("member", "struct")]
    [InlineData("initializer", "clone")]
    [InlineData("member", "clone")]
    public void AStoreThatDoesNotRetainAnOwnedAliasIsAdmitted(string store, string source)
    {
        var model = new HandBuiltModel();
        IMistType type = source switch
        {
            "immutable" or "immutable-erased" => model.Type("String"),
            "struct" => HandBuiltModel.Struct("Point"),
            _ => HandBuiltModel.Class("Item"),
        };
        var f = new Stores(type: source == "immutable-erased" ? model.Type("Object") : type);
        var local = new LocalVariable("value", type);
        Expression value = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        value = source switch
        {
            "fresh" => Stores.Fresh(type),
            "clone" => new CloneExpression(HandBuiltModel.Node(37), value),
            "immutable-erased" => new ImplicitConversionExpression(HandBuiltModel.Node(37), value, f.Item, []),
            _ => value,
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(type)), f.Store(store, value));

        Assert.Empty(f.Analyze(body));
    }

    [Theory]
    [InlineData("alias", "member")]
    [InlineData("alias", "initializer")]
    [InlineData("alias", "coalescing")]
    [InlineData("separate", "member")]
    [InlineData("separate", "initializer")]
    public void AnOwnedFieldReadThroughASelectedReceiverCannotEscapeIntoANonOwningField(string other, string store)
    {
        var source = new Stores(owning: true);
        var f = new Stores(type: source.Item);
        var holder = new LocalVariable("owner", source.Holder) { Ownership = OwnershipKind.Owned };
        var slot = new LocalVariable("slot", source.Holder) { IsRef = other == "alias", IsReadonly = other == "alias" };
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), slot), new LocalReferenceExpression(HandBuiltModel.Node(), holder), source.Holder);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(holder, Stores.Fresh(source.Holder)),
            HandBuiltModel.Block(new LocalDeclarationStatement(slot, other == "alias" ? new LocalReferenceExpression(HandBuiltModel.Node(), holder) : Stores.Fresh(source.Holder)),
                f.Store(store, source.Access(receiver, source.Field, 37))),
            new LocalDeclarationStatement(new LocalVariable("moved", source.Holder) { Ownership = OwnershipKind.Owned }, new LocalReferenceExpression(HandBuiltModel.Node(73), holder)));

        var diagnostic = Assert.Single(f.Analyze(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("'Value'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("initializer")]
    public void AFieldReadThroughASelectedReceiverThatLeavesNoOwnedAliasIsAdmitted(string store)
    {
        var source = new Stores(type: HandBuiltModel.Class("Item"));
        var f = new Stores(type: source.Item);
        var first = new LocalVariable("first", source.Holder);
        var second = new LocalVariable("second", source.Holder);
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), first), new LocalReferenceExpression(HandBuiltModel.Node(), second), source.Holder);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(first, Stores.Fresh(source.Holder)),
            new LocalDeclarationStatement(second, Stores.Fresh(source.Holder)),
            f.Store(store, source.Access(receiver, source.Field, 37)));

        Assert.Empty(f.Analyze(body));
    }

    [Theory]
    [InlineData("computed", "member")]
    [InlineData("computed", "initializer")]
    [InlineData("computed-this", "member")]
    [InlineData("computed-this", "initializer")]
    [InlineData("unowned", "member")]
    [InlineData("unowned", "initializer")]
    [InlineData("shared-holder", "member")]
    [InlineData("shared-holder", "initializer")]
    [InlineData("struct", "member")]
    [InlineData("struct", "initializer")]
    public void APropertyReadThatLeavesNoOwnedAliasIsAdmitted(string kind, string store)
    {
        var source = new Stores(type: kind == "struct" ? HandBuiltModel.Struct("Point") : HandBuiltModel.Class("Item"));
        var f = new Stores(type: source.Item);
        var child = source.Property("Child", source.Item, auto: !kind.StartsWith("computed", StringComparison.Ordinal));
        var holder = new LocalVariable("owner", source.Holder);
        var value = kind == "computed-this"
            ? new PropertyReferenceExpression(HandBuiltModel.Node(37), child)
            : (Expression)source.Read(new LocalReferenceExpression(HandBuiltModel.Node(), holder), child, 37);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(holder, Stores.Fresh(source.Holder)), f.Store(store, value));

        Assert.Empty(f.Analyze(body));
    }

    private static (Stores Owner, Stores Middle) Nested()
    {
        var middle = new Stores(owning: true);
        return (new Stores(owning: true, type: middle.Holder), middle);
    }

    private static Expression Receiver(Stores owner, bool explicitThis)
    {
        return explicitThis
            ? owner.Access(new ThisExpression(HandBuiltModel.Node(), owner.Holder), owner.Field)
            : new FieldReferenceExpression(HandBuiltModel.Node(), owner.Field);
    }

    private sealed class Stores
    {
        public Stores(bool owning = false, IMistType? type = null)
        {
            Item = type ?? HandBuiltModel.OwnedClass("Item");
            Holder = owning ? HandBuiltModel.OwnedClass("Holder") : HandBuiltModel.Class("Holder");
            Field = new Field("Value", owning ? Item : Model.Type("Object"), OwnershipKind.Unrestricted, default) { DeclaringType = Holder };
            Holder.FieldsList.Add(Field);
        }

        public HandBuiltModel Model { get; } = new();

        public IMistType Item { get; }

        public ClassType Holder { get; }

        public Field Field { get; }

        public static NewExpression Fresh(IMistType type)
        {
            return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        }

        public IReadOnlyList<Diagnostic> Analyze(Block body, ClassType? receiver = null, ThisTier? level = null)
        {
            var owner = receiver ?? Holder;
            var member = new Method("Store", Model.Type("Void"), [], default)
            {
                DeclaringType = owner,
                DeclaredThisTier = level,
                Body = body,
            };
            return Model.Analyze(new OwnershipCheckAnalyzer(), body, [Holder], owner, member);
        }

        public static ExpressionStatement Write(LocalVariable target, Expression value, bool coalescing)
        {
            return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), target), value, target.Type, isCoalescing: coalescing));
        }

        public MemberAccessExpression Access(Expression receiver, Field field, int offset = 0)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, Holder, []));
        }

        public Property Property(string name, IMistType type, bool auto)
        {
            return new Property(name, type, default) { DeclaringType = Holder, Getter = new PropertyAccessor { IsAuto = auto }, Setter = new PropertyAccessor { IsAuto = auto } };
        }

        public MemberAccessExpression Read(Expression receiver, Property property, int offset = 0)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, property.Name, property.Type, member: new PropertyResult(property, Holder, []));
        }

        public ExpressionStatement Store(string store, Expression value)
        {
            if(store == "initializer")
            {
                var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(31), Field.Name, value, Field.Type, member: new FieldResult(Field, Holder, []));
                return new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), Holder, [], null, [entry], []));
            }

            var field = store == "static" ? new Field(Field.Name, Field.Type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = Holder } : Field;
            Expression target = store is "direct" or "static" or "direct-coalescing" ? new FieldReferenceExpression(HandBuiltModel.Node(), field) : Access(Fresh(Holder), field);
            return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, Field.Type, isCoalescing: store.EndsWith("coalescing", StringComparison.Ordinal)));
        }
    }
}