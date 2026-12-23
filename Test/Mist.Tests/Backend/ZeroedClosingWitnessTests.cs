using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// The witness a struct reads when CLR code zeroed it, as <see cref="ClosingWitnesses"/> describes.
/// </summary>
[Trait("Tier", "2")]
public sealed class ZeroedClosingWitnessTests
{
    private const string Kept = "public readonly MistClosing<T> __closing_T;";
    private const string Shared = "public static readonly MistClosing<T> Zeroed = MistDescribedAttribute.On(typeof(T), false) ? null : Plain;";

    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly StructType tester = HandBuiltModel.Struct("Tester<>");

    private IMistType Text => slots.Refinements.Built.Type("String");

    public ZeroedClosingWitnessTests()
    {
        ClosingWitnesses.Reset();
        ring = Ring(slots, out capacity);
        Testing(tester);
    }

    [Fact]
    public void AStructClosedWithAValueRoutedClosingAndAPlainTypeReadsTheSharedWitnessWhereItHasNone()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(tester, slots.Closed(ring, slots.Literal(3))), slots.Closed(tester, slots.Int));

        var lines = TypeBody(tester);

        Assert.Contains("private readonly MistWitness<T> __closing_Tǀ;", lines);
        Assert.Contains("internal readonly MistClosing<T> __closing_T => __closing_Tǀ.Read;", lines);
        Assert.Contains("this.__closing_Tǀ = new MistWitness<T>(__closing_T);", lines);
        Assert.Contains("return (x is var __e1 && __closing_T.Is(__e1));", lines);
        Assert.DoesNotContain(Kept, lines);
        Assert.Contains(Shared, Runtime());
    }

    [Fact]
    public void AMissingWitnessEqualsTheOneItIsReadAs()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(tester, slots.Closed(ring, slots.Literal(3))), slots.Closed(tester, slots.Int));

        var runtime = Runtime();

        Assert.Contains("public MistClosing<T> Read => given ?? MistClosing<T>.Zeroed;", runtime);
        Assert.Contains("public override bool Equals(object other) => other is MistWitness<T> held && object.Equals(Read, held.Read);", runtime);
        Assert.Contains("public override int GetHashCode() => Read?.GetHashCode() ?? 0;", runtime);
    }

    [Fact]
    public void AStructClosedWithAUnionReadsTheSharedWitnessInAProgramThatRoutesNoSlotByValue()
    {
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = Decided(slots.Closed(tester, new UnionType([slots.Int, Text])), slots.Closed(tester, slots.Int));

        var lines = TypeBody(tester);

        Assert.Contains("internal readonly MistClosing<T> __closing_T => __closing_Tǀ.Read;", lines);
        Assert.DoesNotContain(Kept, lines);
        Assert.Contains(Shared, Runtime());
    }

    [Fact]
    public void AProgramWhoseWitnessedTypesAreAllClassesKeepsItsCSharp()
    {
        var kept = HandBuiltModel.Class("Kept<>");
        Testing(kept);
        using var routes = SlotRoutes.Enter([]);
        var union = new UnionType([slots.Int, Text]);
        using var witnesses = Decided(slots.Closed(kept, union));

        Assert.Contains(Kept, TypeBody(kept));
        Assert.DoesNotContain(Carrier(union).Concat(Runtime()), line => line.Contains("MistDescribe", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCarrierOfAUnionThatHoldsNoSlotAnswersWithItsWitness()
    {
        using var routes = SlotRoutes.Enter([]);
        var union = new UnionType([slots.Int, Text]);
        using var witnesses = Decided(slots.Closed(tester, union));

        var carrier = Carrier(union);

        Assert.Contains(carrier, line => line.EndsWith("struct Union_Int32_String : MistDescribes", StringComparison.Ordinal));
        Assert.Contains(carrier, line => line.StartsWith("object MistDescribes.Describe() => new MistClosing<Union_Int32_String>([], static (__v, __s) => ", StringComparison.Ordinal));
        Assert.Contains("public static readonly MistClosing<T> Zeroed = default(T) is MistDescribes described ? (MistClosing<T>)described.Describe() : "
            + "MistDescribedAttribute.On(typeof(T), false) ? null : Plain;", Runtime());
    }

    [Fact]
    public void ACarrierGivesNoAnswerWhereTheUnionHoldsASlotOrSharesItWithAUnionThatAsksAnotherQuestion()
    {
        var plain = new UnionType([slots.Int, Text]);
        var refined = new UnionType([slots.ZeroOrPositive, Text]);
        var routed = new UnionType([slots.Closed(ring, slots.Literal(3)), Text]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(tester, plain), slots.Closed(tester, refined), slots.Closed(tester, routed));

        Assert.Equal(UnionCarrierNames.CarrierName(plain), UnionCarrierNames.CarrierName(refined));
        Assert.DoesNotContain(Carrier(plain).Concat(Carrier(refined)).Concat(Carrier(routed)), line => line.Contains("MistDescribes", StringComparison.Ordinal));
    }

    [Fact]
    public void AClassWhichClrCodeDoesNotZeroKeepsItsWitnessInAField()
    {
        var kept = HandBuiltModel.Class("Kept<>");
        Testing(kept);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(kept, slots.Closed(ring, slots.Literal(3))), slots.Closed(kept, slots.Int));

        Assert.Contains(Kept, TypeBody(kept));
    }

    [Fact]
    public void OnlyATypeWhoseClosingNeedsAWitnessOfItsOwnIsMarked()
    {
        var closing = slots.Closed(ring, slots.Literal(3));
        var text = slots.Refinements.Built.Type("String");
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(tester, closing));

        Assert.Equal("[MistDescribed(true)]", TypeBody(ring)[0]);
        Assert.Contains("[MistDescribed(true)]", Carrier(new UnionType([closing, text])));
        Assert.Contains("[MistDescribed(false)]", Carrier(new UnionType([slots.Int, text])));
        Assert.DoesNotContain(TypeBody(tester), line => line.StartsWith("[MistDescribed", StringComparison.Ordinal));
    }

    private void Testing(ConcreteType type)
    {
        type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var t = new TypeParameter("T", 0, type.Scope, type);
        type.TypeParametersList.Add(t);
        var test = Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "x"), Tested(t, null));
        type.MethodsList.Add(new Method("Is", slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Scope = type.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(test, slots.Refinements.Bool)),
        });
    }

    private IDisposable Decided(params ConstructedType[] created)
    {
        var program = HandBuiltModel.Class("Program");
        program.MethodsList.Add(new Method("Main", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = program,
            Scope = program.Scope,
            Body = HandBuiltModel.Block([.. created.Select(type => HandBuiltRefinements.Evaluate(new NewExpression(HandBuiltModel.Node(), type, [], null, [], null)))]),
        });
        var unit = new CompilationUnit { SourcePath = "Program.mist" };
        unit.Types.AddRange([ring, .. created.Select(type => (DeclaredType)type.Definition).Distinct(), program]);
        var model = slots.Refinements.Built.Model;
        (model.SelfAssembly ?? model.AddSelfAssembly("App", isLibrary: true)).CompilationUnits.Add(unit);
        var diagnostics = new DiagnosticBag();
        var witnesses = ClosingWitnesses.Enter(model, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return witnesses;
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var model = slots.Refinements.Built.Model;
        BodyEmitter.ResetTemporaries();
        var lines = Written(writer => TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
        return lines;
    }

    private static List<string> Carrier(UnionType union)
    {
        return Written(writer => UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union, new Dictionary<string, UnionType>(), writer));
    }

    private static List<string> Runtime()
    {
        return Written(ClosingWitnesses.Emit);
    }

    private static List<string> Written(Action<CSharpWriter> emit)
    {
        var writer = new CSharpWriter();
        emit(writer);
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}