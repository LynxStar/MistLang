using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnitResultSlotsDecisionTests
{
    private readonly HandBuiltModel model = new();

    private readonly TypeParameter open = new("T", 0, HandBuiltModel.Class("Program").Scope, declaringType: null);

    private IMistType Void => model.Type("Void");

    [Theory]
    [InlineData("T", "void", true)]
    [InlineData("T", "int", false)]
    [InlineData("void", "void", false)]
    [InlineData("Task<T>", "Task<void>", true)]
    [InlineData("Task<T>", "Task<int>", false)]
    [InlineData("Task<void>", "Task<void>", false)]
    [InlineData("T", "Task<void>", false)]
    public void ASlotWantsTheUnitWhereItsOpenResultClosesToVoid(string declared, string closed, bool yields)
    {
        Assert.Equal(yields, UnitResultSlots.Yields(Function(declared), Function(closed)));
        Assert.Equal(yields, UnitResultSlots.Yields(Optional(Function(declared)), Optional(Function(closed))));
    }

    [Fact]
    public void AnOptionalSlotIsSpelledOptional()
    {
        Assert.Equal("System.Func<Void>?", UnitResultSlots.Slot(Optional(Function("T")), Optional(Function("void"))));
        Assert.Null(UnitResultSlots.Slot(Optional(Function("T")), Optional(Function("int"))));
    }

    [Theory]
    [InlineData("void", true)]
    [InlineData("T", false)]
    [InlineData("bare", true)]
    public void AFieldHoldsItsSpelledTypeUnlessItsDeclarationClosedIt(string declared, bool holds)
    {
        var box = HandBuiltModel.Class("Box");
        var field = new Field("F", declared == "bare" ? open : Function(declared), OwnershipKind.Unrestricted, default) { DeclaringType = box };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("box", box));

        Assert.Equal(holds, UnitResultSlots.HoldsItsSpelledType(
            new MemberAccessExpression(HandBuiltModel.Node(), receiver, "F", Function("void"), member: new FieldResult(field, box, [])), enclosing: null));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("method")]
    [InlineData("indexer")]
    [InlineData("supplied-indexer")]
    public void AnInheritedMemberHoldsWhatTheBaseClauseWrites(string member)
    {
        foreach(var isImplicit in member.EndsWith("indexer", StringComparison.Ordinal) ? [false] : new[] { false, true })
        {
            Assert.False(Inherited(member, clause => new FunctionType([], clause), isImplicit));
            Assert.True(Inherited(member, _ => Function("void"), isImplicit));
        }

        Assert.True(Inherited(member, clause => clause, isImplicit: false));
    }

    private static bool Inherited(string member, Func<TypeParameter, IMistType> written, bool isImplicit)
    {
        var holder = HandBuiltModel.Class("Holder");
        var held = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(held);
        var derived = HandBuiltModel.Class("Mid");
        var passed = new TypeParameter("U", 0, derived.Scope, derived);
        derived.TypeParametersList.Add(passed);
        var clause = new ConstructedType(holder, [written(passed)]);
        derived.BaseType = clause;

        var node = HandBuiltModel.Node();
        var receiver = new LocalReferenceExpression(node, new LocalVariable("m", derived));
        var field = new Field("F", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        var property = new Property("P", held, default) { DeclaringType = holder };
        var method = new Method("G", held, [], default) { DeclaringType = holder };
        var indexer = member == "indexer" ? new Indexer(held, [], default) { DeclaringType = holder } : null;
        Expression read = member switch
        {
            "field" => isImplicit ? new FieldReferenceExpression(node, field) : new MemberAccessExpression(node, receiver, "F", held, member: new FieldResult(field, holder, [clause])),
            "property" => isImplicit ? new PropertyReferenceExpression(node, property) { BaseConstructions = [clause] }
                : new MemberAccessExpression(node, receiver, "P", held, member: new PropertyResult(property, holder, [clause])),
            "method" => new InvocationExpression(node, isImplicit ? new MethodReferenceExpression(node, method, []) : new MemberAccessExpression(node, receiver, "G", held), [], held, method, [])
            {
                ReceiverPath = [clause],
            },
            _ => new IndexExpression(node, receiver, receiver, held) { Indexer = indexer, ReceiverPath = [clause] },
        };

        return UnitResultSlots.HoldsItsSpelledType(read, derived);
    }

    [Theory]
    [InlineData("void", "System.Func<int, Void>")]
    [InlineData("Task<void>", "System.Func<int, System.Threading.Tasks.Task<Void>>")]
    public void TheSlotIsSpelledWithTheUnitItWantsBack(string result, string spelled)
    {
        Assert.Equal(spelled, UnitResultSlots.Function(new FunctionType([model.Type("Int32")], Type(result))));
    }

    private UnionType Optional(IMistType type)
    {
        return (UnionType)model.Interner.GetOrCreateUnionType([type, Void]);
    }

    private FunctionType Function(string result)
    {
        return new FunctionType([], Type(result));
    }

    private IMistType Type(string name)
    {
        return name switch
        {
            "T" => open,
            "int" => model.Type("Int32"),
            "void" => Void,
            _ => model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [Type(name[5..^1])]),
        };
    }
}