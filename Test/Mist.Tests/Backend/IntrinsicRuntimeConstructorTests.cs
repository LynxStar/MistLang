using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using ProgramModelType = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "4")]
public sealed class IntrinsicRuntimeConstructorTests
{
    [Fact]
    public void AnIntrinsicOffersThePublicConstructorsItsRuntimeTypeHasAndDeclaresNone()
    {
        var model = new ProgramModelType();
        AmbientProviderTestHelper.RegisterStandardTypes(model);
        using var provider = AmbientProviderTestHelper.ProviderOver(new DiagnosticBag(), typeof(object).Assembly.Location);
        provider.BuildAndRegister(model);

        Assert.Equal(["Array", "Array, Int32, Int32", "Char, Int32", "ReadOnlySpan"], offered("String"));
        Assert.Contains("Int32, Int32, Int32, Boolean, Byte", offered("Decimal"));
        Assert.Empty(offered("Int32"));

        IEnumerable<string> offered(string name)
        {
            var intrinsic = Assert.IsAssignableFrom<ConcreteType>(model.TypesByFQN[$"Standard.{name}"]);
            Assert.Empty(intrinsic.ConstructorsList);
            return intrinsic.RuntimeConstructors!.Value
                .Select(constructor => string.Join(", ", constructor.ParametersList.Select(parameter => parameter.Type.Name.Split('<')[0])))
                .Order(StringComparer.Ordinal);
        }
    }
}