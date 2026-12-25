using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The binder decides applicability from every constraint (generic-discipline-and-borrow-contracts Requirement 15.2), and
/// C# chooses again from the ones it has a form of.
/// </summary>
[Trait("Tier", "2")]
public sealed class ErasedConstraintNameTests
{
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly IMistType text;
    private readonly ClassType word;

    public ErasedConstraintNameTests()
    {
        text = built.Type("String");
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        word = Declare(new ClassType("Word", "Probe", new Scope(null), null, null));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Readonly, true, true)]
    [InlineData(TypeParameterConstraintKind.Readonly, false, true)]
    [InlineData(TypeParameterConstraintKind.Struct, true, false)]
    [InlineData(TypeParameterConstraintKind.Mutable, true, false)]
    public void OnlyASlotACSharpCallCouldStillChooseIsRenamed(TypeParameterConstraintKind constraint, bool throughParameter, bool renamed)
    {
        var chosen = Take("IA", null);
        var rival = Take("IB", constraint);
        Call(chosen, throughParameter ? Bounded(chosen, rival) : Holding(chosen, rival));

        using var names = OverloadNames.Enter(built.Model);

        Assert.Null(OverloadNames.Of(chosen));
        Assert.Equal(renamed ? "Take\u01C0U\u01C0Probe_dIB" : null, OverloadNames.Of(rival));
    }

    [Fact]
    public void ASlotNoCallReachesBesideAnotherKeepsItsName()
    {
        var chosen = Take("IA", null);
        var rival = Take("IB", TypeParameterConstraintKind.Readonly);
        Call(chosen, Bounded(chosen));

        using var names = OverloadNames.Enter(built.Model);

        Assert.Null(OverloadNames.Of(rival));
    }

    [Theory]
    [InlineData(3, true, true)]
    [InlineData(3, false, true)]
    [InlineData(2, true, false)]
    [InlineData(null, true, false)]
    public void ASlotApartOnlyInArrayLength_IsRenamedWhereACallReachesBoth(int? length, bool throughParameter, bool renamed)
    {
        var chosen = Go("IA", Sized(2));
        var rival = Go("IB", length is { } own ? Sized(own) : built.Type("Int32"));
        Call(chosen, throughParameter ? Bounded(chosen, rival) : Holding(chosen, rival));

        using var names = OverloadNames.Enter(built.Model);

        Assert.Equal(renamed ? "Go\u01C0int_a3_z\u01C0Probe_dIB" : null, OverloadNames.Of(rival));
        Assert.Null(OverloadNames.Of(chosen));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ASlotCSharpTellsApartByAClassBesideAnArray_KeepsItsName(bool structure, bool choosesArray, bool renamed)
    {
        IMistType type = structure ? Declare(new StructType("View", "Probe", new Scope(null), null, null)) : word;
        var chosen = Go("IA", choosesArray ? Sized(2) : type);
        var rival = Go("IB", choosesArray ? type : Sized(2));
        Call(chosen, Bounded(chosen, rival));

        using var names = OverloadNames.Enter(built.Model);

        Assert.Equal(renamed, OverloadNames.Of(rival) is not null || OverloadNames.Of(chosen) is not null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyForOneType_ReachesARenamedSlotThroughThatTypesOwnAnswer(bool structure)
    {
        var slot = Go("IA", Sized(2));
        ConcreteType type = structure ? Declare(new StructType("Own", "Probe", new Scope(null), null, null)) : word;
        type.BaseAbstractTypes.Add(slot.DeclaringType!);
        _ = DeclarationFragments.Method(type, "Go", text, Sized(2));
        var parameter = Bounded(slot);

        using var names = OverloadNames.Enter([], rechosen: [slot]);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [type]));

        Assert.Equal(structure ? "Go" : null, QualifiedCall.Name(parameter, slot));
        Assert.Same(structure ? null : slot.DeclaringType, QualifiedCall.Through(parameter, slot));
    }

    [Theory]
    [InlineData(true, "Take\u01C0U\u01C0Probe_dIB")]
    [InlineData(false, "Take")]
    public void AQualifiedMemberImplementsTheSlotByTheNameItIsEmittedUnder(bool renamed, string expected)
    {
        var slot = Take("IB", TypeParameterConstraintKind.Readonly);
        var qualified = Generic(word, "Take", TypeParameterConstraintKind.Readonly);

        using var names = OverloadNames.Enter([], rechosen: renamed ? [slot] : []);

        Assert.Equal(expected, OverloadNames.Answered(qualified, slot.DeclaringType!));
    }

    private void Call(Method selected, IMistType held)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(held), "Take", text, [word]);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [HandBuiltModel.Literal(word)], text, selected, [word]);
        var program = Declare(new ClassType("Program", "Probe", new Scope(null), null, null));
        program.MethodsList.Add(new Method("Run", text, [], DeclarationFragments.Public)
        {
            DeclaringType = program,
            Scope = new MethodScope(program.Scope),
            Body = DeclarationFragments.Returning(call),
        });
    }

    private static TypeParameter Bounded(params Method[] slots)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(slots.Select(slot => new TypeConstraint(slot.DeclaringType!)));
        return parameter;
    }

    private AbstractType Holding(params Method[] slots)
    {
        var type = Declare(new AbstractType("IBoth", "Probe", new Scope(null), null, null));
        type.BaseAbstractTypes.AddRange(slots.Select(slot => slot.DeclaringType!));
        return type;
    }

    private Method Go(string owner, IMistType parameter)
    {
        return DeclarationFragments.Method(Declare(new AbstractType(owner, "Probe", new Scope(null), null, null)), "Go", text, parameter);
    }

    private IMistType Sized(long length)
    {
        return SizedSequenceTypes.ArrayOf(built.Type("Int32"), length);
    }

    private Method Take(string owner, TypeParameterConstraintKind? constraint)
    {
        return Generic(Declare(new AbstractType(owner, "Probe", new Scope(null), null, null)), "Take", constraint);
    }

    private Method Generic(MemberType owner, string name, TypeParameterConstraintKind? constraint)
    {
        var method = DeclarationFragments.Method(owner, name, text);
        var parameter = new TypeParameter("U", 0, method.Scope, null);
        method.TypeParametersList.Add(parameter);
        method.ParametersList.Add(new Parameter("u", parameter));
        if(constraint is { } kind)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return method;
    }

    private T Declare<T>(T type) where T : MemberType
    {
        type.Assembly = built.Model.Assemblies.Single(assembly => assembly.CompilationUnits.Contains(unit));
        type.Modifiers = DeclarationFragments.Public;
        unit.Types.Add(type);
        return type;
    }
}