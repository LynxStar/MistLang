using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("direct")]
    [InlineData("static")]
    [InlineData("coalescing")]
    [InlineData("direct-coalescing")]
    public void AnOwnedBindingCannotEscapeIntoAFieldOfAnOrdinaryType(string store)
    {
        var (f, engine) = Shared();
        var local = new LocalVariable("value", engine) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(engine)), f.Store(store, Erased(f, new LocalReferenceExpression(HandBuiltModel.Node(), local))));

        var diagnostic = Assert.Single(HandOutRules(f.Model, body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("'value'", diagnostic.Message);
        Assert.Contains("'Object'", diagnostic.Message);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void ARejectedStoreDoesNotMakeALaterOwnedMoveLookShared(string store)
    {
        var (f, engine) = Shared();
        var local = new LocalVariable("value", engine) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var moved = new LocalVariable("moved", engine) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(engine)),
            f.Store(store, Erased(f, new LocalReferenceExpression(HandBuiltModel.Node(), local))),
            new LocalDeclarationStatement(moved, new LocalReferenceExpression(HandBuiltModel.Node(73), local)));

        var diagnostic = Assert.Single(HandOutRules(f.Model, body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwnedFieldOfAnOwnedLocalCannotEscapeIntoAFieldOfAnOrdinaryType(string store)
    {
        var (f, engine) = Shared();
        var owner = new Stores(owning: true, type: engine, ownedHolder: true);
        var local = new LocalVariable("owner", owner.Holder) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var value = owner.Access(new LocalReferenceExpression(HandBuiltModel.Node(), local), owner.Field);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, Stores.Fresh(owner.Holder)), f.Store(store, Erased(f, value)));

        var diagnostic = Assert.Single(HandOutRules(f.Model, body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("'owner.Value'", diagnostic.Message);
    }

    [Theory]
    [InlineData("initializer", false)]
    [InlineData("member", false)]
    [InlineData("initializer", true)]
    [InlineData("member", true)]
    public void AFieldOfAnOwnedThisCannotEscapeIntoAFieldOfAnOrdinaryType(string store, bool explicitThis)
    {
        var (f, engine) = Shared();
        var owner = new Stores(owning: true, type: engine, ownedHolder: true);
        Expression value = explicitThis
            ? owner.Access(new ThisExpression(HandBuiltModel.Node(), owner.Holder), owner.Field)
            : new FieldReferenceExpression(HandBuiltModel.Node(), owner.Field);
        var body = HandBuiltModel.Block(f.Store(store, Erased(f, value)));

        var diagnostic = Assert.Single(HandOutRules(f.Model, body, owner.Holder, owner.Method(ThisTier.Borrowed)));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("initializer")]
    [InlineData("member")]
    [InlineData("coalescing")]
    public void AnOwnedReceiverCannotEscapeIntoAFieldOfAnOrdinaryType(string store)
    {
        var (f, engine) = Shared();
        var receiver = new Stores(type: engine, ownedHolder: true);
        var body = HandBuiltModel.Block(f.Store(store, Erased(f, new ThisExpression(HandBuiltModel.Node(), receiver.Holder))));

        var diagnostic = Assert.Single(HandOutRules(f.Model, body, receiver.Holder, receiver.Method(ThisTier.Owned)));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("'this'", diagnostic.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefLocalNamingAnUnqualifiedOwningFieldIsThatField(bool isRef)
    {
        var f = new Stores(owning: true, type: Stores.OwnedClass("Item"), ownedHolder: true);
        var value = new LocalVariable("value", f.Item) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var alias = new LocalVariable("slot", f.Item) { IsRef = isRef };
        var taken = new LocalVariable("taken", f.Item) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(value, Stores.Fresh(f.Item)),
            new LocalDeclarationStatement(alias, new FieldReferenceExpression(HandBuiltModel.Node(), f.Field)),
            Stores.Write(alias, new LocalReferenceExpression(HandBuiltModel.Node(), value), coalescing: false),
            new LocalDeclarationStatement(taken, new LocalReferenceExpression(HandBuiltModel.Node(37), alias)),
            new ExpressionStatement(new LocalReferenceExpression(HandBuiltModel.Node(73), value)));

        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer()];
        var member = f.Method(ThisTier.Borrowed);
        var diagnostics = analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, body, owner: f.Holder, member: member)).ToList();

        Assert.Equal(["MIST0227@73", isRef ? "MIST0584@37" : "MIST0264@37"], diagnostics.Select(d => $"{d.Number.Value}@{Assert.IsType<SourceRange>(d.Location).Offset}").Order(StringComparer.Ordinal));
        Assert.StartsWith(isRef ? "Cannot move out of 'Value'" : "Cannot move this value into owned binding 'taken': local 'slot'", diagnostics.Single(d => d.Number.Value != "MIST0227").Message, StringComparison.Ordinal);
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

    private static IReadOnlyList<Diagnostic> HandOutRules(HandBuiltModel model, Block body, MistType? owner = null, object? member = null)
    {
        return [.. model.Analyze(new OwnershipAnalyzer(), body, owner: owner, member: member), .. model.Analyze(new HandOutAnalyzer(), body, owner: owner, member: member)];
    }

    private static (Stores Destination, ClassType Engine) Shared()
    {
        var model = new HandBuiltModel();
        return (new Stores(type: model.Type("Object")), Stores.OwnedClass("Engine"));
    }

    private static ImplicitConversionExpression Erased(Stores destination, Expression value)
    {
        return new ImplicitConversionExpression(HandBuiltModel.Node(37), value, destination.Item, []);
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

        public Method Method(ThisTier? receiver)
        {
            return new Method("Store", Model.Type("Void"), [], default) { DeclaringType = Holder, DeclaredThisTier = receiver };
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