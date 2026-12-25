using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ClassBoundDecisionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("enum", true)]
    [InlineData("optional enum", true)]
    [InlineData("class", false)]
    [InlineData(".NET enum", false)]
    public void ABoundIsReleasedWhereAMistEnumFillsIt(string argument, bool released)
    {
        var parameter = Parameter("T");
        var mode = Enum(argument == ".NET enum" ? MistAssemblyKind.Ambient : MistAssemblyKind.Self);
        IMistType filled = argument switch
        {
            "class" => HandBuiltModel.Class("Cat"),
            "optional enum" => new UnionType([mode, built.Type("Void")]),
            _ => mode,
        };

        Assert.Equal(released, ClassBounds.Decide([(parameter, filled)], []).Contains(parameter));
    }

    [Fact]
    public void AReleasedBoundReachesWhatItsParameterIsHandedToAndTheAnswersOfItsSlot()
    {
        var (outer, inner, apart) = (Parameter("T"), Parameter("U"), Parameter("V"));
        var (slot, answer) = (Method(out var slotted), Method(out var answered));

        var released = ClassBounds.Decide(
            [(outer, Enum(MistAssemblyKind.Self)), (inner, outer), (slotted, inner), (apart, HandBuiltModel.Class("Cat"))], [(slot, answer)]);

        Assert.Equal([outer, inner, slotted, answered], released);
    }

    [Fact]
    public void ABoundDotNetDeclaresIsNeverReleased()
    {
        var parameter = Parameter("T");
        parameter.ClrDeclaresClass = true;

        Assert.Empty(ClassBounds.Decide([(parameter, Enum(MistAssemblyKind.Self))], []));
    }

    [Fact]
    public void AReleasedParameterIsNeitherBoundedNorAReferenceInCSharp()
    {
        var parameter = Parameter("T");
        Assert.Equal(["class"], ConstraintEmitter.Parts(parameter, liftSlots: false));
        Assert.True(TypeNameEmitter.IsReferenceKind(parameter));

        using var bounds = ClassBounds.Enter([parameter]);

        Assert.Empty(ConstraintEmitter.Parts(parameter, liftSlots: false));
        Assert.False(TypeNameEmitter.IsReferenceKind(parameter));
    }

    private static Method Method(out TypeParameter parameter)
    {
        parameter = Parameter("M");
        var method = new Method("Take", parameter, [], default);
        method.TypeParametersList.Add(parameter);
        return method;
    }

    private static TypeParameter Parameter(string name)
    {
        var parameter = new TypeParameter(name, 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        return parameter;
    }

    private EnumType Enum(MistAssemblyKind kind)
    {
        return new EnumType("Mode", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", kind), UnderlyingType = built.Type("Int32") };
    }
}