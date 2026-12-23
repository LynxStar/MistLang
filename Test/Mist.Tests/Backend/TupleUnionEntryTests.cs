using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A tuple converts element by element (type-unions 6.1), also where the tuple itself enters a union or an optional,
/// which C# does not do for an element that enters its union through a factory.
/// </summary>
[Trait("Tier", "2")]
public sealed class TupleUnionEntryTests
{
    private const string Enter = "Union_IHolder_String.FromIHolder";
    private const string Entering = "(" + Enter + "(__e1.Item1), __e1.Item2)";

    private readonly HandBuiltModel model = new();
    private readonly AbstractType holder = new("IHolder", "Probe", new Scope(null), null, null);

    [Fact]
    public void ATupleValueEntersTheConstituentItsElementsReach()
    {
        const string carrier = "Union_String_Tuple_2_Choice_IHolder_String_Int32";
        var slot = new UnionType([Wide(), model.Type("String")]);

        Assert.Equal($"{carrier} x = (pair is var __e1 ? ({carrier})({Entering}) : default);", Emit(slot, Local("pair", Narrow())));
        Assert.Equal($"{carrier} x = ({carrier})(({Enter}(held), 1));", Emit(slot, Literal()));
    }

    [Fact]
    public void ATupleValueEntersAnOptionalOfTheTupleItsElementsReach()
    {
        const string spelled = "(Union_IHolder_String, int)?";

        Assert.Equal($"{spelled} x = (pair is var __e1 ? {Entering} : default);", Emit(Optional(Wide()), Local("pair", Narrow())));
        Assert.Equal($"{spelled} x = ({Enter}(held), 1);", Emit(Optional(Wide()), Literal()));
        Assert.Equal(
            $"{spelled} x = (pair is var __e2 ? (__e2 is {{ }} __e3 ? {Entering.Replace("__e1", "__e3", StringComparison.Ordinal)} : default({spelled})) : default);",
            Emit(Optional(Wide()), Local("pair", Optional(Narrow()))));
    }

    [Fact]
    public void AnOptionalElementEntersTheUnionThatHoldsItsAbsence()
    {
        var either = new UnionType([holder, model.Type("String"), model.Type("Void")]);
        var emitted = Emit(new TupleType([either, model.Type("Int32")]), Local("pair", new TupleType([Optional(Held()), model.Type("Int32")])));

        Assert.Contains("(__e2.Item1 is { } __e3 ? Union_IHolder_String_Void.FromIHolder(__e3) : ", emitted);
        Assert.EndsWith(", __e2.Item2) : default);", emitted);
    }

    [Fact]
    public void AFallbackTupleEntersTheTupleItStandsInFor()
    {
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), Local("held", Optional(Wide())), Local("pair", Narrow()), Wide());

        Assert.Equal($"(Union_IHolder_String, int) x = held ?? (pair is var __e1 ? {Entering} : default);", Emit(Wide(), coalesce));
    }

    private ClassType Held()
    {
        var held = HandBuiltModel.Class("Holder");
        held.BaseAbstractTypes.Add(holder);
        return held;
    }

    private TupleType Narrow()
    {
        return new TupleType([Held(), model.Type("Int32")]);
    }

    private TupleType Wide()
    {
        return new TupleType([new UnionType([holder, model.Type("String")]), model.Type("Int32")]);
    }

    private TupleLiteralExpression Literal()
    {
        var narrow = Narrow();
        return new TupleLiteralExpression(HandBuiltModel.Node(), [Local("held", narrow.ElementTypes[0]), HandBuiltModel.Literal(model.Type("Int32"), 1)], [], narrow);
    }

    private UnionType Optional(IMistType type)
    {
        return new UnionType([type, model.Type("Void")]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Emit(IMistType slot, Expression value)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("x", slot), value), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}