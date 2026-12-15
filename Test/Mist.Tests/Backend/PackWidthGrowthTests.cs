using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackWidthGrowthTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType owner = HandBuiltModel.Class("Program");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecursiveSpreadWithAnExtraElement_ReportsItsPackAndUse(bool hasScalarParameter)
    {
        var grow = Method("Grow");
        var integer = built.Type("Int32");
        if(hasScalarParameter)
        {
            grow.TypeParametersList.Add(new TypeParameter("T", 0, grow.Scope, null));
        }

        var pack = AddPack(grow, "Ts");
        var seed = Pack(integer);
        var growing = Pack(new SpreadType(pack), integer);
        IReadOnlyList<IMistType> seedArguments = hasScalarParameter ? [integer, seed] : [seed];
        IReadOnlyList<IMistType> growingArguments = hasScalarParameter ? [integer, growing] : [growing];
        built.Model.VariadicUses.Record(grow, seedArguments);
        built.Model.GenericCalls.Record(grow, growingArguments);
        built.Model.ConstructorConstraintClosures.RecordMethod(
            grow, growingArguments, TypeSubstitution.ForMethod(grow, growingArguments), HandBuiltModel.Node(17));

        var growth = Assert.IsType<SpecializationUse>(MonomorphSet.Discover(built.Model).Growth);
        Assert.Same(pack, growth.Parameter);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        growth.Report(built.Model, diagnostics, BackendDiagnostics.UnboundedPackSpecialization, new NameValue(growth.Parameter.Name));
        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.UnboundedPackSpecialization.Number, error.Number);
        Assert.Equal(17, Assert.IsType<SourceRange>(error.Location).Offset);
        Assert.Contains("'Ts'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GrowthInAMutualCycle_ReportsTheSpreadingCallThatAddsAnElement()
    {
        var first = Method("First");
        var second = Method("Second");
        var a = AddPack(first, "A");
        var b = AddPack(second, "B");
        var growing = Pack(new SpreadType(b), built.Type("Int32"));
        built.Model.VariadicUses.Record(first, [Pack()]);
        built.Model.GenericCalls.Record(second, [Pack(new SpreadType(a))]);
        built.Model.GenericCalls.Record(first, [growing]);

        var growth = Assert.IsType<SpecializationUse>(MonomorphSet.Discover(built.Model).Growth);
        Assert.Same(a, growth.Parameter);
        Assert.Same(growing, growth.Argument);
    }

    [Fact]
    public void ASpreadOfAPackThatIsResetToEmpty_OnlyGrowsOnce()
    {
        var method = Method("Forward");
        var a = AddPack(method, "A");
        var b = AddPack(method, "B");
        var element = built.Type("Int32");
        built.Model.VariadicUses.Record(method, [Pack(element), Pack(element)]);
        built.Model.GenericCalls.Record(method, [Pack(new SpreadType(a), new SpreadType(b)), Pack()]);

        var discovered = MonomorphSet.Discover(built.Model);

        Assert.Null(discovered.Growth);
        Assert.Equal(["1_1", "2_0"], discovered.Methods.WidthsOf(method).Select(widths => string.Join("_", widths)));
    }

    private Method Method(string name)
    {
        return new Method(name, built.Type("Int32"), [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new Scope(owner.Scope),
        };
    }

    private static TypeParameter AddPack(Method method, string name)
    {
        var pack = new TypeParameter(name, method.TypeParametersList.Count, method.Scope, null)
        {
            PackKind = TypePackKind.Bracketed,
            IsDependent = true,
        };
        method.TypeParametersList.Add(pack);
        return pack;
    }

    private IMistType Pack(params IMistType[] elements)
    {
        return built.Interner.LiftPack(built.Type("Type"), new TypePackValue(elements));
    }
}