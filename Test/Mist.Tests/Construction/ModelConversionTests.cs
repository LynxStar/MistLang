using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "3")]
public sealed class ModelConversionTests
{
    [Fact]
    public void ConversionRulesAreAvailableBeforeProjectionAndSurviveAnEmptyProvider()
    {
        var options = new CompilerOptions("", [], BackendId.CSharp, "", "", "App", "App")
        {
            EmittedConversions = new CSharpConversions(),
        };
        var provider = new EmptyProvider(options.EmittedConversions);

        var model = ProgramModelBuilder.Build(new MistCompilation([]), options, new DiagnosticBag(), provider);

        Assert.Same(options.EmittedConversions, Assert.IsType<Model>(model).TypeInterner.Emitted);
    }

    private sealed class EmptyProvider(IEmittedConversions expected) : IAmbientTypeProvider
    {
        public void BuildAndRegister(Model programModel)
        {
            Assert.Same(expected, programModel.TypeInterner.Emitted);
        }
    }
}