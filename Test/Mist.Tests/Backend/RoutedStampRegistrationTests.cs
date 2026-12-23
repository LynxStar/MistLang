using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// The value <see cref="StorageStamping"/> registers for a type argument that holds a value-routed struct.
/// </summary>
[Trait("Tier", "2")]
public sealed class RoutedStampRegistrationTests
{
    private const string Registered = "if(type == typeof(CellHolder))\n        {\n            return CellHolder.__CreateDefault();";

    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;
    private readonly StructType holder;
    private readonly Method blank;
    private readonly TypeParameter t;

    public RoutedStampRegistrationTests()
    {
        cell = Cell(slots, out n);
        holder = HandBuiltModel.Struct("CellHolder");
        holder.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        holder.FieldsList.Add(new Field("cell", slots.Closed(cell, slots.Literal(7)), default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder });
        blank = new Method("Blank", slots.Int, [], new MemberModifiers { IsStatic = true });
        t = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = blank };
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        blank.TypeParametersList.Add(t);
    }

    [Fact]
    public void AStructHoldingAValueRoutedOneIsRegisteredThoughItDeclaresNoDefault()
    {
        using var routes = SlotRoutes.Enter([n]);

        var (emitted, runtime, _) = Emit(holder);

        Assert.Equal("MistStamp.Array(new T[2])", emitted);
        Assert.Contains(Registered, runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AStructDerivedFromTheHolderIsRegisteredToo()
    {
        using var routes = SlotRoutes.Enter([n]);
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = holder;

        Assert.Contains("if(type == typeof(Derived))", Emit(derived).Runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessWithNoStampOfItsOwnReadsTheHolder()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        var (emitted, runtime, closings) = Emit(holder);

        Assert.Equal("MistArray.Stamp(new T[2], __closing_T.Stamp())", emitted);
        Assert.Contains(Registered, runtime, StringComparison.Ordinal);
        Assert.Contains("return stamp == null ? MistDefault<T>.Value : stamp(Values);", closings, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingWhoseCSharpTypeOtherClosingsShareIsNotRegistered()
    {
        using var routes = SlotRoutes.Enter([n]);

        Assert.DoesNotContain("typeof(", Emit(slots.Closed(cell, slots.Literal(7))).Runtime.Replace("typeof(T)", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingTheWitnessStampsIsNotRegisteredThoughItDeclaresADefault()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        _ = GenericDefaultShapes.Slot(cell, "size", slots.Int, HandBuiltModel.Literal(slots.Int, 5L));
        var captured = Capture(slots, Count(slots));

        Assert.DoesNotContain("typeof(Probe.Cell", Emit(slots.Closed(cell, captured.Value)).Runtime, StringComparison.Ordinal);
    }

    [Fact]
    public void AProgramThatRoutesNoSlotByValueRegistersNothingForTheHolder()
    {
        using var routes = SlotRoutes.Enter([]);

        Assert.DoesNotContain("CellHolder", Emit(holder).Runtime, StringComparison.Ordinal);
    }

    private (string Emitted, string Runtime, string Closings) Emit(IMistType argument)
    {
        var model = slots.Refinements.Built.Model;
        model.GenericCalls.Record(blank, [argument]);
        var creation = new ArrayCreationExpression(HandBuiltModel.Node(), t, HandBuiltModel.Literal(slots.Int, 2L), t);
        var writer = new CSharpWriter();
        var runtime = new CSharpWriter();
        var closings = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            BodyEmitter.EmitExpression(creation, writer, new DiagnosticBag());
            StorageStamping.Emit(runtime);
            ClosingWitnesses.Emit(closings);
        }

        return (writer.ToString(), Unix(runtime), Unix(closings));
    }

    private static string Unix(CSharpWriter writer)
    {
        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}