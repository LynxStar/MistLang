using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("direct")]
    [InlineData("static")]
    [InlineData("coalescing")]
    public void AStoreIntoAFieldRefusedAtItsDeclarationIsNotReportedAgain(string store)
    {
        var engine = HandBuiltModel.Class("Engine");
        engine.Modifiers = new MemberModifiers { IsOwned = true };
        var f = new Stores(type: engine);
        var local = new LocalVariable("value", engine) { Ownership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(engine)), f.Store(store, new LocalReferenceExpression(HandBuiltModel.Node(37), local)));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData("initializer", false)]
    [InlineData("member", false)]
    [InlineData("initializer", true)]
    [InlineData("member", true)]
    public void AnOwnedFieldReachedThroughANonOwningFieldOfThisIsAdmitted(string store, bool explicitThis)
    {
        var (owner, middle) = Nested(middleOwned: false);
        var target = new Stores(type: middle.Item);
        var body = HandBuiltModel.Block(target.Store(store, middle.Access(Receiver(owner, explicitThis), middle.Field, 37)));

        Assert.Empty(target.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData("shared", "member")]
    [InlineData("shared", "initializer")]
    [InlineData("non-owning-field", "member")]
    [InlineData("non-owning-field", "initializer")]
    public void AValueReadThroughARefLocalThatLeavesNoOwnedAliasIsAdmitted(string aliased, string store)
    {
        var plain = new Stores();
        var f = new Stores(type: plain.Item);
        var local = new LocalVariable("value", f.Item) { Ownership = aliased == "shared" ? OwnershipKind.Unrestricted : OwnershipKind.Owned };
        var holder = new LocalVariable("holder", plain.Holder);
        var slot = new LocalVariable("slot", f.Item) { IsRef = true };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(f.Item)),
            new LocalDeclarationStatement(holder, Stores.Fresh(plain.Holder)),
            new LocalDeclarationStatement(slot, aliased == "non-owning-field"
                ? plain.Access(new LocalReferenceExpression(HandBuiltModel.Node(), holder), plain.Field)
                : new LocalReferenceExpression(HandBuiltModel.Node(), local)),
            f.Store(store, new LocalReferenceExpression(HandBuiltModel.Node(37), slot)));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData("shared-holder", "member")]
    [InlineData("shared-holder", "initializer")]
    [InlineData("non-owning-field", "member")]
    [InlineData("non-owning-field", "initializer")]
    public void AFieldReadThroughARefLocalReceiverThatLeavesNoOwnedAliasIsAdmitted(string aliased, string store)
    {
        var source = new Stores(owning: aliased == "shared-holder");
        var f = new Stores(type: source.Item);
        var holder = new LocalVariable("owner", source.Holder) { Ownership = aliased == "shared-holder" ? OwnershipKind.Unrestricted : OwnershipKind.Owned };
        var slot = new LocalVariable("slot", source.Holder) { IsRef = true };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(holder, Stores.Fresh(source.Holder)),
            new LocalDeclarationStatement(slot, new LocalReferenceExpression(HandBuiltModel.Node(), holder)),
            f.Store(store, source.Access(new LocalReferenceExpression(HandBuiltModel.Node(), slot), source.Field, 37)));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteToAnOwnedLocalIsAdmitted(bool coalescing)
    {
        var f = new Stores(owning: true, type: Stores.OwnedClass("Item"), ownedHolder: true);
        var local = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned };
        var other = new LocalVariable("other", f.Item) { Ownership = OwnershipKind.Owned };
        var statements = new List<Statement>
        {
            new LocalDeclarationStatement(local, Stores.Fresh(f.Item)),
            new LocalDeclarationStatement(other, Stores.Fresh(f.Item)),
            Stores.Write(other, new LocalReferenceExpression(HandBuiltModel.Node(37), local), coalescing)
        };

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block([.. statements])));
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwningFieldTakesTheValueAndMakesALaterReadFail(string store)
    {
        var f = new Stores(owning: true, type: Stores.OwnedClass("Item"), ownedHolder: true);
        var local = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned };
        var value = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        var later = new LocalReferenceExpression(HandBuiltModel.Node(73), local);
        var declaration = new LocalDeclarationStatement(local, Stores.Fresh(f.Item));
        var stored = f.Store(store, value);

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(declaration, stored)));
        var diagnostic = Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(declaration, stored, new ExpressionStatement(later))));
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
        var local = new LocalVariable("value", type) { Ownership = source == "shared" ? OwnershipKind.Unrestricted : OwnershipKind.Owned };
        Expression value = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        value = source switch
        {
            "fresh" => Stores.Fresh(type),
            "clone" => new CloneExpression(HandBuiltModel.Node(37), value),
            "immutable-erased" => new ImplicitConversionExpression(HandBuiltModel.Node(37), value, f.Item, []),
            _ => value,
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(type)), f.Store(store, value));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData("member")]
    [InlineData("initializer")]
    public void AFieldReadThroughASelectedReceiverThatLeavesNoOwnedAliasIsAdmitted(string store)
    {
        var source = new Stores(owning: true);
        var f = new Stores(type: source.Item);
        var first = new LocalVariable("first", source.Holder);
        var second = new LocalVariable("second", source.Holder);
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), first), new LocalReferenceExpression(HandBuiltModel.Node(), second), source.Holder);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(first, Stores.Fresh(source.Holder)),
            new LocalDeclarationStatement(second, Stores.Fresh(source.Holder)),
            f.Store(store, source.Access(receiver, source.Field, 37)));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    private static (Stores Owner, Stores Middle) Nested(bool middleOwned)
    {
        var middle = new Stores(owning: true);
        return (new Stores(owning: middleOwned, type: middle.Holder), middle);
    }

    private static Expression Receiver(Stores owner, bool explicitThis)
    {
        return explicitThis
            ? owner.Access(new ThisExpression(HandBuiltModel.Node(), owner.Holder), owner.Field)
            : new FieldReferenceExpression(HandBuiltModel.Node(), owner.Field);
    }

    private sealed class Stores
    {
        public Stores(bool owning = false, IMistType? type = null, bool ownedHolder = false)
        {
            Item = type ?? HandBuiltModel.Class("Item");
            Holder = ownedHolder ? OwnedClass("Holder") : HandBuiltModel.Class("Holder");
            Field = new Field("Value", Item, owning ? OwnershipKind.Owned : OwnershipKind.Unrestricted, default) { DeclaringType = Holder };
            Holder.FieldsList.Add(Field);
        }

        public HandBuiltModel Model { get; } = new();

        public IMistType Item { get; }

        public ClassType Holder { get; }

        public Field Field { get; }

        public static ClassType OwnedClass(string name)
        {
            var type = HandBuiltModel.Class(name);
            type.Modifiers = new MemberModifiers { IsOwned = true };
            return type;
        }

        public static NewExpression Fresh(IMistType type)
        {
            return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        }

        public static ExpressionStatement Write(LocalVariable target, Expression value, bool coalescing)
        {
            return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), target), value, target.Type, isCoalescing: coalescing));
        }

        public MemberAccessExpression Access(Expression receiver, Field field, int offset = 0)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, Holder, []));
        }

        public ExpressionStatement Store(string store, Expression value)
        {
            if(store == "initializer")
            {
                var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(31), Field.Name, value, Field.Type, member: new FieldResult(Field, Holder, []));
                return new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), Holder, [], null, [entry], []));
            }

            var field = store == "static" ? new Field(Field.Name, Item, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = Holder } : Field;
            Expression target = store is "direct" or "static" or "direct-coalescing" ? new FieldReferenceExpression(HandBuiltModel.Node(), field) : Access(Fresh(Holder), field);
            return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, Field.Type, isCoalescing: store.EndsWith("coalescing", StringComparison.Ordinal)));
        }
    }
}