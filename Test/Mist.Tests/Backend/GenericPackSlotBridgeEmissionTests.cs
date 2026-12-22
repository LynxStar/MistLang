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
public sealed class GenericPackSlotBridgeEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = Public };
    private readonly AbstractType mapper = new("IMapper<>", "Probe", new Scope(null), null, null) { Modifiers = Public };
    private readonly TypeParameter pack;

    public GenericPackSlotBridgeEmissionTests()
    {
        pack = Parameter(mapper, mapper.Scope, "TArgs");
        pack.PackKind = TypePackKind.Unbracketed;
    }

    [Theory]
    [InlineData("", "", "string Probe.IMapper_2<int, int>.Map<T>((int, int) args) => this.Map<T>(args.Item1, args.Item2);")]
    [InlineData("default", "default", "string Probe.IMapper_2<int, int>.Map<T>(System.Func<T> __default_T, (int, int) args) => this.Map<T>(__default_T, args.Item1, args.Item2);")]
    [InlineData("new(Int32)", "new(Int32)", "string Probe.IMapper_2<int, int>.Map<T>(System.Func<int, T> __construct_T_0, (int, int) args) => this.Map<T>(__construct_T_0, args.Item1, args.Item2);")]
    [InlineData("context", "context", "string Probe.IMapper_2<int, int>.Map<T>(System.Type __context_0, (int, int) args) => this.Map<T>(__context_0, args.Item1, args.Item2);")]
    [InlineData("default", "", "string Probe.IMapper_2<int, int>.Map<T>(System.Func<T> __default_T, (int, int) args) => this.Map<T>(args.Item1, args.Item2);")]
    [InlineData("struct", "new()", "string Probe.IMapper_2<int, int>.Map<T>((int, int) args) => this.Map<T>(() => new T(), args.Item1, args.Item2);")]
    public void ASlotsHiddenParameters_AreDeclaredAndHandedToTheAnswerThatRequiresThem(string promised, string required, string bridge)
    {
        var type = Conformer(width: 2);
        Slot(promised);
        _ = Answer(type, "U", required, width: 2);

        Assert.Equal(bridge, Bridge(type));
    }

    [Fact]
    public void AnEmptyPack_LeavesOnlyTheHiddenArguments()
    {
        var type = Conformer(width: 0);
        Slot("default");
        _ = Answer(type, "U", "default", width: 0);

        Assert.Equal("string Probe.IMapper_0.Map<T>(System.Func<T> __default_T, System.ValueTuple args) => this.Map<T>(__default_T);", Bridge(type));
    }

    [Fact]
    public void AnOptionalOfTheSlotsParameter_IsBridgedInTheCopyTheSlotIsCalledThrough()
    {
        var assembly = built.Model.AddSelfAssembly("Probe");
        var unit = new CompilationUnit { SourcePath = "mapper.mist" };
        assembly.CompilationUnits.Add(unit);
        var type = Conformer(width: 2);
        Slot("");
        foreach(var method in (Method[])[mapper.MethodsList[0], Answer(type, "U", "", width: 2)])
        {
            var parameter = method.TypeParametersList[0];
            parameter.DeclaringMethod = method;
            method.ParametersList.Add(new Parameter("seed", built.Interner.GetOrCreateUnionType([parameter, built.Type("Void")])));
        }

        foreach(var declared in (MemberType[])[mapper, type])
        {
            declared.Assembly = assembly;
            _ = built.Model.RegisterType(declared);
            unit.Types.Add(declared);
        }

        built.Model.GenericCalls.Record(mapper.MethodsList[0], [integer]);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(
            "string Probe.IMapper_2<int, int>.Map__Standard_Int32((int, int) args, int? seed) => this.Map__Standard_Int32(args.Item1, args.Item2, seed);",
            Bridge(type));
    }

    [Fact]
    public void AnOverloadRequiringMoreThanTheSlot_IsPassedOverForTheOneThatAnswersIt()
    {
        var type = Conformer(width: 2);
        Slot("");
        Answer(type, "U", "class", width: 2).ConstraintOverloadName = "Map\u02b90";
        Answer(type, "V", "", width: 2).ConstraintOverloadName = "Map\u02b91";

        Assert.Equal("string Probe.IMapper_2<int, int>.Map<T>((int, int) args) => this.Map\u02b91<T>(args.Item1, args.Item2);", Bridge(type));
    }

    private ClassType Conformer(int width)
    {
        var type = HandBuiltModel.Class("Mapper");
        type.Modifiers = Public;
        type.BaseAbstractTypes.Add(new ConstructedType(mapper,
            [new LiftedType(built.Type("Type"), new TypePackValue([.. Enumerable.Repeat<IMistType>(integer, width)]))]));
        return type;
    }

    private void Slot(string constraint)
    {
        _ = Generic(mapper, "T", constraint, new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true });
    }

    private Method Answer(ClassType type, string name, string constraint, int width)
    {
        return Generic(type, name, constraint, [.. Enumerable.Range(0, width).Select(i => new Parameter($"p{i}", integer))]);
    }

    private Method Generic(MemberType owner, string name, string constraint, params Parameter[] parameters)
    {
        var method = new Method("Map", built.Type("String"), [.. parameters], Public)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
        };
        var parameter = Parameter(method, new Scope(owner.Scope), name);
        owner.MethodsList.Add(method);

        switch(constraint)
        {
            case "":
                break;
            case "context":
                method.ContextBindingsList.Add(new ContextBinding(parameter, "value"));
                break;
            default:
                parameter.ConstraintsList.Add(constraint switch
                {
                    "class" => new KeywordConstraint(TypeParameterConstraintKind.Class),
                    "struct" => new KeywordConstraint(TypeParameterConstraintKind.Struct),
                    "default" => new KeywordConstraint(TypeParameterConstraintKind.Default),
                    "new()" => new ConstructorConstraint([]),
                    _ => new ConstructorConstraint([integer]),
                });
                break;
        }

        return method;
    }

    private string Bridge(ClassType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            PackSlotBridgeEmitter.Emit(type, writer, diagnostics, ref any);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}