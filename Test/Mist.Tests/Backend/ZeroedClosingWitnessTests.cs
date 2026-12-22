using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
/// The witness a struct reads when CLR code zeroed it (runtime-dependent-values design, <em>Identity by value: a closing
/// as a type argument</em>), over a hand-built program that closes one struct with a value-routed closing and with a plain
/// type: the plain closing reads the shared witness, and the types that need a witness of their own are marked, so that
/// the runtime gives a struct closed with one no answer.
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

    public ZeroedClosingWitnessTests()
    {
        ring = Ring(slots, out capacity);
        Testing(tester);
    }

    [Fact]
    public void AStructClosedWithAValueRoutedClosingAndAPlainTypeReadsTheSharedWitnessWhereItHasNone()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = Decided(slots.Closed(tester, slots.Closed(ring, slots.Literal(3))), slots.Closed(tester, slots.Int));

        var lines = TypeBody(tester);

        Assert.Contains("private readonly MistClosing<T> __closing_Tǀ;", lines);
        Assert.Contains("internal readonly MistClosing<T> __closing_T => __closing_Tǀ ?? MistClosing<T>.Zeroed;", lines);
        Assert.Contains("this.__closing_Tǀ = __closing_T == MistClosing<T>.Zeroed ? null! : __closing_T;", lines);
        Assert.Contains("return (x is var __e1 && __closing_T.Is(__e1));", lines);
        Assert.DoesNotContain(Kept, lines);
        Assert.Contains(Shared, Runtime());
    }

    [Fact]
    public void AProgramThatRoutesNoSlotByValueKeepsItsCSharp()
    {
        using var routes = SlotRoutes.Enter([]);
        var union = new UnionType([slots.Int, slots.Refinements.Built.Type("String")]);
        using var witnesses = Decided(slots.Closed(tester, union), slots.Closed(tester, slots.Int));

        var lines = TypeBody(tester);

        Assert.Contains(Kept, lines);
        Assert.Contains("this.__closing_T = __closing_T;", lines);
        Assert.DoesNotContain(TypeBody(ring).Concat(Carrier(union)).Concat(Runtime()), line => line.Contains("MistDescribed", StringComparison.Ordinal));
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
        return Written(writer => UnionCarrierEmitter.Emit("Carrier", union, new Dictionary<string, UnionType>(), writer));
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