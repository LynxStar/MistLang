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
    [InlineData("T", "void", false, true)]
    [InlineData("T", "void", true, true)]
    [InlineData("T", "int", false, false)]
    [InlineData("void", "void", false, false)]
    [InlineData("Task<T>", "Task<void>", true, true)]
    [InlineData("Task<T>", "Task<void>", false, false)]
    [InlineData("Task<T>", "Task<int>", true, false)]
    [InlineData("Task<void>", "Task<void>", true, false)]
    [InlineData("T", "Task<void>", true, false)]
    public void ALambdaYieldsTheUnitWhereItsBodySuppliesAnOpenResultClosedToVoid(string declared, string closed, bool isAsync, bool yields)
    {
        Assert.Equal(yields, UnitResultSlots.Yields(Lambda(closed, isAsync), Function(declared), Function(closed)));
        Assert.Equal(yields, UnitResultSlots.Yields(Lambda(closed, isAsync), Optional(Function(declared)), Optional(Function(closed))));
    }

    [Fact]
    public void AnOptionalSlotIsSpelledOptional()
    {
        Assert.Equal("System.Func<Void>?", UnitResultSlots.Slot(Lambda("void", false), Optional(Function("T")), Optional(Function("void"))));
        Assert.Null(UnitResultSlots.Slot(Lambda("void", false), Optional(Function("T")), Optional(Function("int"))));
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
            new MemberAccessExpression(HandBuiltModel.Node(), receiver, "F", Function("void"), member: new FieldResult(field, box, []))));
    }

    [Theory]
    [InlineData("void", "System.Func<int, Void>")]
    [InlineData("Task<void>", "System.Func<int, System.Threading.Tasks.Task<Void>>")]
    public void TheSlotIsSpelledWithTheUnitItWantsBack(string result, string spelled)
    {
        Assert.Equal(spelled, UnitResultSlots.Function(new FunctionType([model.Type("Int32")], Type(result))));
    }

    private LambdaExpression Lambda(string result, bool isAsync)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(), false, Function(result)) { IsAsync = isAsync };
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