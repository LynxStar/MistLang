using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackSlotBridgeEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);

    [Theory]
    [InlineData("Adder", "int Probe.IApplier_2<int, int, int>.Apply((int, int) args) => this.Apply(args.Item1, args.Item2);")]
    [InlineData("Lengther", "int Probe.IApplier_1<string, int>.Apply(System.ValueTuple<string> args) => this.Apply(args.Item1);")]
    [InlineData("Constant", "int Probe.IApplier_0<int>.Apply(System.ValueTuple args) => this.Apply();")]
    [InlineData("Printer", "void Probe.IHandler_2<int, bool>.Handle(string tag, (int, bool) args) => this.Handle(tag, args.Item1, args.Item2);")]
    [InlineData("Pre", "int Probe.IApplier_3<int, T1, T2, int>.Apply((int, T1, T2) args) => this.Apply(args.Item1, (args.Item2, args.Item3));")]
    [InlineData("Own", "int Probe.ICounter_2<int, int>.Count((int, int) args) => this.Count(args.Item1, args.Item2);")]
    public void AMemberWrittenAtThePacksArity_IsReachedThroughAnExplicitImplementation(string typeName, string bridge)
    {
        _ = Assert.Single(Lines(Emit(typeName)), line => line == bridge);
    }

    [Theory]
    [InlineData("Boxed")]
    [InlineData("Plain")]
    public void AMemberThatAlreadyTakesTheTuple_NeedsNone(string typeName)
    {
        Assert.DoesNotContain(Lines(Emit(typeName)), line => line.Contains("=> this.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Plain", 1)]
    [InlineData("Own", 0)]
    public void ADefaultIsRestatedOnlyWhereTheConformerDidNotWriteItsOwn(string typeName, int restated)
    {
        Assert.Equal(restated, Lines(Emit(typeName)).Count(line => line == "public int Count((int, int) args)"));
    }

    [Fact]
    public void AConformerEmittedPerInstantiation_BridgesThroughThePackItsInstanceCloses()
    {
        var kept = Conformer("Kept");
        var instance = new ConstructedType(kept, [Pack(built.Type("String"))]);
        using var specialization = TypeEmitter.Specializing(instance);

        _ = Assert.Single(
            Lines(Emit(kept)),
            line => line == "int Probe.IApplier_2<int, string, int>.Apply((int, string) args) => this.Apply(args.Item1, System.ValueTuple.Create(args.Item2));");
    }

    [Fact]
    public void AReferenceReturningSlot_ForwardsTheAnswersReference()
    {
        var cell = HandBuiltModel.Class("Cell");
        cell.Modifiers = Public;
        AddSlot(cell, "IPlace<>", "Place", integer, [integer, integer], [], [new Parameter("a", integer), new Parameter("b", integer)],
            modifiers: Public with { IsRef = true });

        _ = Assert.Single(Lines(Emit(cell)),
            line => line == "ref int Probe.IPlace_2<int, int>.Place((int, int) args) => ref this.Place(args.Item1, args.Item2);");
    }

    [Theory]
    [InlineData(false, "string Probe.IRun_2<int, bool>.Run((int, bool) args) => this.__Run_Runner0(args.Item1, args.Item2);")]
    [InlineData(true, "string Probe.IRun_2<int, bool>.Run((int, bool) args) => this.Other(args.Item1, args.Item2);")]
    public void AQualifiedOrMappedAnswerIsTheOnlyImplementationOfThePackSlot(bool mapped, string bridge)
    {
        var text = built.Type("String");
        var boolean = built.Type("Boolean");
        Parameter[] written = [new("a", integer), new("b", boolean)];
        var runner = HandBuiltModel.Class("Runner");
        runner.Modifiers = Public;
        AddSlot(runner, "IRun<>", "Run", text, [integer, boolean], [], written);
        var closing = Assert.IsType<ConstructedType>(Assert.Single(runner.BaseAbstractTypes));
        var answer = new Method(mapped ? "Other" : "Run", text, [.. written], Public)
        {
            DeclaringType = runner,
            Body = HandBuiltModel.Block(),
            ImplementedClosing = mapped ? null : closing,
        };
        runner.MethodsList.Add(answer);
        if(mapped)
        {
            var slot = Assert.IsType<AbstractType>(closing.Definition).MethodsList[0];
            var target = new Method("Run", text, [.. written], Public) { DeclaringType = slot.DeclaringType };
            runner.BaseAbstractTypes.Clear();
            runner.ConformancesList.Add(new ConformanceDeclaration(
                runner, closing, "Probe", [new MethodMapping(answer, target, closing) { DeclaredSlot = slot }], [], HandBuiltModel.Node()));
        }

        var lines = Lines(Emit(runner));

        Assert.Equal([bridge], lines.Where(line => line.Contains("Probe.IRun_2<int, bool>.Run(", StringComparison.Ordinal)));
        Assert.Equal(mapped, lines.Exists(line => line.EndsWith("((int, bool) args) => this.Other(args.Item1, args.Item2);", StringComparison.Ordinal)
            && line.StartsWith("protected ", StringComparison.Ordinal)));
    }

    private string Emit(string typeName)
    {
        var declared = Conformer(typeName);
        using var monomorph = Monomorph.For(declared.TypeParametersList, [2])?.Enter();
        return Emit(declared);
    }

    private ClassType Conformer(string name)
    {
        var conformer = HandBuiltModel.Class(name is "Pre" or "Boxed" or "Kept" ? $"{name}<>" : name);
        conformer.Modifiers = Public;
        var typePack = name switch
        {
            "Pre" or "Kept" => AddPack(conformer, "TRest"),
            "Boxed" => AddPack(conformer, "TArgs"),
            _ => null,
        };
        if(name == "Kept")
        {
            typePack!.PackKind = TypePackKind.Bracketed;
            typePack.PackLength = 1;
            conformer.FieldsList.Add(new Field("Last", new UnionType([typePack.ElementAt(0), built.Type("Void")]), OwnershipKind.Unrestricted, Public)
            {
                DeclaringType = conformer,
            });
        }

        var text = built.Type("String");
        var boolean = built.Type("Boolean");
        var voidType = built.Type("Void");
        switch(name)
        {
            case "Printer":
                AddSlot(conformer, "IHandler<>", "Handle", voidType, [integer, boolean], [new Parameter("tag", text)],
                    [new Parameter("a", integer), new Parameter("b", boolean)]);
                break;
            case "Plain":
            case "Own":
                AddSlot(conformer, "ICounter<>", "Count", integer, [integer, integer], [],
                    name == "Own" ? [new Parameter("a", integer), new Parameter("b", integer)] : null,
                    Returning(HandBuiltModel.Literal(integer, 7L)));
                break;
            default:
                var (elements, parameters) = name switch
                {
                    "Adder" => ((IMistType[])[integer, integer], (Parameter[])[new("a", integer), new("b", integer)]),
                    "Lengther" => ([text], [new("s", text)]),
                    "Pre" or "Kept" => ([integer, new SpreadType(typePack!)], [new("first", integer), Packed("rest", typePack!)]),
                    "Boxed" => ([new SpreadType(typePack!)], [Packed("args", typePack!)]),
                    "Constant" => ([], []),
                    _ => throw new ArgumentOutOfRangeException(nameof(name)),
                };
                AddSlot(conformer, "IApplier<,>", "Apply", integer, elements, [], parameters);
                break;
        }

        return conformer;
    }

    private void AddSlot(ClassType conformer, string interfaceName, string methodName, IMistType returns,
        IMistType[] elements, Parameter[] prefix, Parameter[]? implementation, Block? defaultBody = null, MemberModifiers? modifiers = null)
    {
        var slotOwner = new AbstractType(interfaceName, "Probe", new Scope(null), null, null) { Modifiers = Public };
        var pack = AddPack(slotOwner, "TArgs");
        var results = interfaceName == "IApplier<,>" ? Parameter(slotOwner, slotOwner.Scope, "TResult") : null;
        slotOwner.MethodsList.Add(new Method(methodName, results ?? returns, [.. prefix, Packed("args", pack)], modifiers ?? Public)
        {
            DeclaringType = slotOwner,
            Body = defaultBody,
        });
        var bound = Pack(elements);
        conformer.BaseAbstractTypes.Add(new ConstructedType(slotOwner, results is null ? [bound] : [bound, returns]));
        if(implementation is not null)
        {
            conformer.MethodsList.Add(new Method(methodName, returns, [.. prefix, .. implementation], modifiers ?? Public)
            {
                DeclaringType = conformer,
                Body = HandBuiltModel.Block(),
            });
        }
    }

    private static TypeParameter AddPack(MemberType owner, string name)
    {
        var pack = Parameter(owner, owner.Scope, name);
        pack.PackKind = TypePackKind.Unbracketed;
        return pack;
    }

    private LiftedType Pack(params IMistType[] elements)
    {
        return new LiftedType(built.Type("Type"), new TypePackValue(elements));
    }

    private static Parameter Packed(string name, TypeParameter pack)
    {
        return new Parameter(name, new TupleType([new SpreadType(pack)])) { IsFlattened = true };
    }

    private static string Emit(ClassType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static List<string> Lines(string emitted)
    {
        return [.. emitted.Split('\n').Select(line => line.Trim())];
    }
}