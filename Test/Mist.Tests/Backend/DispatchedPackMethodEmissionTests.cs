using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DispatchedPackMethodEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "hand-built.mist" };
    private readonly MistAssembly self;
    private readonly AbstractType contract;
    private readonly ClassType answering;

    public DispatchedPackMethodEmissionTests()
    {
        self = built.Model.AddSelfAssembly("Probe");
        self.CompilationUnits.Add(unit);
        contract = Declare(new AbstractType("IP", "Probe", new Scope(null), null, null));
        answering = Declare(new ClassType("S", "Probe", new Scope(null), null, null));
        answering.BaseAbstractTypes.Add(contract);
        CallAt(Pack(contract), widths: [1, 2]);
    }

    [Fact]
    public void AnAnswerIsWrittenAtEachWidthItsSlotIsCalledAt()
    {
        var answer = Pack(answering);

        Assert.Equal(["1", "2"], MonomorphSet.Discover(built.Model).Methods.WidthsOf(answer).Select(widths => string.Join("_", widths)));
        AssertWrites(Emit(answering), "public int Add_1<T1>(System.ValueTuple<T1> args)", "public int Add_2<T1, T2>((T1, T2) args)");
    }

    [Fact]
    public void AnInheritedAnswerIsWrittenWhereItIsDeclared()
    {
        var parent = Declare(new ClassType("Parent", "Probe", new Scope(null), null, null));
        _ = Pack(parent);
        answering.BaseType = parent;

        AssertWrites(Emit(parent), "public int Add_1<T1>(System.ValueTuple<T1> args)", "public int Add_2<T1, T2>((T1, T2) args)");
    }

    [Fact]
    public void AnAsynchronousAnswerCompletesItsSlotAtEachWidth()
    {
        built.Model.TaskDrops.RecordDrop(Pack(answering));

        AssertWrites(Emit(answering),
            "int Probe.IP.Add_1<T1>(System.ValueTuple<T1> args) => this.Add_1<T1>(args).GetAwaiter().GetResult();",
            "int Probe.IP.Add_2<T1, T2>((T1, T2) args) => this.Add_2<T1, T2>(args).GetAwaiter().GetResult();");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQualifiedAnswerImplementsItsSlotAtEachWidth(bool isAsynchronous)
    {
        var answer = Pack(answering, contract);
        if(isAsynchronous)
        {
            built.Model.TaskDrops.RecordDrop(answer);
        }

        var hidden = QualifiedCall.HiddenName(answer);
        var emitted = Emit(answering);
        Assert.Contains($" {hidden}_1<T1>(System.ValueTuple<T1> args)\n", emitted.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        AssertWrites(emitted, isAsynchronous
            ? [$"int Probe.IP.Add_1<T2>(System.ValueTuple<T2> args) => this.{hidden}_1<T2>(args).GetAwaiter().GetResult();",
                $"int Probe.IP.Add_2<T3, T4>((T3, T4) args) => this.{hidden}_2<T3, T4>(args).GetAwaiter().GetResult();"]
            : [$"int Probe.IP.Add_1<T1>(System.ValueTuple<T1> args) => this.{hidden}_1<T1>(args);",
                $"int Probe.IP.Add_2<T1, T2>((T1, T2) args) => this.{hidden}_2<T1, T2>(args);"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedAnswerBehindAnOverloadApartInItsConstraintKeepsItsSlotAtEachWidth(bool isMapped)
    {
        var parent = Declare(new ClassType("Parent", "Probe", new Scope(null), null, null));
        answering.BaseType = parent;
        _ = Pack(parent);
        Pack(answering).TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        string target;
        if(isMapped)
        {
            var mapping = new MethodMapping(Pack(parent, name: "Join"), contract.MethodsList[0], contract);
            parent.ConformancesList.Add(new ConformanceDeclaration(parent, contract, "Probe", [mapping], [], HandBuiltModel.Node()));
            var relays = Emit(parent).Split('\n').Where(line => line.Contains(" => this.Join_", StringComparison.Ordinal)).ToList();
            target = relays.Select(line => line.Split('<')[0].Split(' ')[^1]).First(InheritedDefaultBridges.IsRelay);
        }
        else
        {
            parent.BaseAbstractTypes.Add(contract);
            target = QualifiedCall.HiddenName(Pack(parent, contract));
        }

        var bridges = Emit(answering).Split('\n').Where(line => line.Contains(" Probe.IP.Add", StringComparison.Ordinal))
            .Select(line => line.Trim()).ToList();

        Assert.Equal(2, bridges.Count);
        Assert.All([1, 2], width => Assert.Contains(bridges, line => line.Contains($"IP.Add_{width}<", StringComparison.Ordinal)
            && line.Contains($"=> this.{target}{(isMapped ? "" : $"_{width}")}<", StringComparison.Ordinal)));
    }

    private static void AssertWrites(string emitted, params string[] expected)
    {
        var lines = emitted.Split('\n').Select(line => line.Trim()).ToList();
        Assert.All(expected, line => Assert.Single(lines, each => each == line));
    }

    private string Emit(ClassType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        using var promotion = AsyncPromotion.Enter(built.Model);
        TypeEmitter.Emit(type, new ConstraintClosureMap(), MonomorphSet.Discover(built.Model).Methods, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private void CallAt(Method slot, int[] widths)
    {
        foreach(var width in widths)
        {
            built.Model.VariadicUses.Record(slot,
                [built.Interner.LiftPack(built.Type("Type"), new TypePackValue([.. Enumerable.Repeat<IMistType>(built.Type("Int32"), width)]))]);
        }
    }

    private Method Pack(MemberType owner, IMistType? closing = null, string name = "Add")
    {
        var scope = new Scope(owner.Scope);
        var pack = new TypeParameter("TArgs", 0, scope, null) { PackKind = TypePackKind.Unbracketed };
        var args = new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true };
        var method = new Method(name, built.Type("Int32"), [args], Public with { Accessibility = closing is null ? Accessibility.Public : Accessibility.Private })
        {
            DeclaringType = owner,
            Scope = scope,
            DeclarationNode = HandBuiltModel.Node(),
            Body = owner is AbstractType ? null : Returning(HandBuiltModel.Literal(built.Type("Int32"), 1L)),
            ImplementedClosing = closing,
        };
        pack.DeclaringMethod = method;
        method.TypeParametersList.Add(pack);
        owner.MethodsList.Add(method);
        return method;
    }

    private T Declare<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = Public;
        unit.Types.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }
}