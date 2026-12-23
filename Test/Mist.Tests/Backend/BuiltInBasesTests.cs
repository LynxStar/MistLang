using System.Collections;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class BuiltInBasesTests
{
    private static readonly Type[] Shelled =
        [typeof(IComparable), typeof(IComparable<>), typeof(ValueType), typeof(IDisposable), typeof(ICloneable), typeof(IList<>), typeof(IStructuralEquatable)];

    [Theory]
    [InlineData(typeof(int), typeof(IComparable), true)]
    [InlineData(typeof(int), typeof(IComparable<int>), true)]
    [InlineData(typeof(int), typeof(ValueType), true)]
    [InlineData(typeof(int), typeof(IDisposable), false)]
    [InlineData(typeof(string), typeof(ICloneable), true)]
    [InlineData(typeof(Array), typeof(IList<>), true)]
    [InlineData(typeof(Array), typeof(IStructuralEquatable), true)]
    public void ABuiltInKeepsTheBasesOfItsClrType(Type builtIn, Type expected, bool held)
    {
        var shells = Shelled.ToDictionary(AmbientTypeResolver.BuildFQN, type => TypeProjector.CreateShell(type, type.Namespace!));
        foreach(var type in Shelled.Where(type => type.IsGenericTypeDefinition))
        {
            Assert.True(TypeParameterProjector.Initialize(Assert.IsAssignableFrom<MemberType>(shells[AmbientTypeResolver.BuildFQN(type)]), type));
        }

        var declared = new StructType(builtIn.Name, "Standard", new Scope(null), null, null);
        var wellKnown = new Dictionary<string, IMistType> { [builtIn.FullName!] = declared };
        var resolver = new AmbientTypeResolver(shells, wellKnown, new TypeInterner(), new DiagnosticBag());

        BuiltInBases.Attach(wellKnown, name => typeof(object).Assembly.GetType(name), resolver);

        Assert.Equal(held, declared.ClrBases!.Value.Contains(resolver.Resolve(expected, declared.Scope)));
    }
}