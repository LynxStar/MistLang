using System.Reflection;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.InteropFixtures;

namespace Mist.Tests.Backend;

/// <summary>
/// The decisions <see cref="AmbientTypeResolver.ResolveStorage"/> makes on its own: one private storage
/// resolver per ambient resolver, the withheld names it inherits, and the guards that keep the nested-generic
/// construction from building a type over something withheld. Each withheld case first resolves the same CLR
/// type with nothing withheld, so the failure is the withholding and not the fixture.
/// </summary>
[Trait("Tier", "2")]
public sealed class AmbientTypeStorageResolverDecisionTests
{
    private static readonly Type PrivateHelper = typeof(PrivateHelperStorage).GetNestedType("Helper", BindingFlags.NonPublic)!;

    private static readonly Type GenericHelper = typeof(PrivateGenericHelperStorage<>).GetNestedType("Helper`1", BindingFlags.NonPublic)!;

    [Fact]
    public void RepeatedStorageResolutionReusesOneStorageOnlyShell()
    {
        var (resolver, holder) = Resolver(typeof(PrivateHelperStorage));

        var first = Assert.IsType<StructType>(resolver.ResolveStorage(PrivateHelper, holder.Scope));

        Assert.Same(first, resolver.ResolveStorage(PrivateHelper, holder.Scope));
    }

    [Fact]
    public void ATypeWithheldBeforeStorageResolutionGetsNoStorageShell()
    {
        var (control, controlHolder) = Resolver(typeof(PrivateHelperStorage));
        _ = Assert.IsType<StructType>(control.ResolveStorage(PrivateHelper, controlHolder.Scope));

        var (resolver, holder) = Resolver(typeof(PrivateHelperStorage));
        resolver.MarkUnavailable([AmbientTypeResolver.BuildFQN(PrivateHelper)]);

        _ = Assert.IsType<ErrorType>(resolver.ResolveStorage(PrivateHelper, holder.Scope));
    }

    [Theory]
    [InlineData(typeof(int), typeof(int), true)]
    [InlineData(typeof(PrimitiveStorage), typeof(int), false)]
    [InlineData(typeof(int), typeof(PrimitiveStorage), false)]
    public void ANestedGenericOverAWithheldTypeIsNeverConstructedAsStorage(Type enclosingArgument, Type ownArgument, bool withholdDefinition)
    {
        var clrType = GenericHelper.MakeGenericType(enclosingArgument, ownArgument);
        var withheld = AmbientTypeResolver.BuildFQN(withholdDefinition ? GenericHelper : typeof(PrimitiveStorage));

        var (control, controlHolder) = Resolver(typeof(PrivateGenericHelperStorage<>));
        var constructed = Assert.IsType<ConstructedType>(control.ResolveStorage(clrType, controlHolder.Scope));
        Assert.Same(controlHolder, constructed.Enclosing!.Definition);

        var (resolver, holder) = Resolver(typeof(PrivateGenericHelperStorage<>));
        resolver.MarkUnavailable([withheld]);

        _ = Assert.IsType<ErrorType>(resolver.ResolveStorage(clrType, holder.Scope));
    }

    private static (AmbientTypeResolver Resolver, StructType Holder) Resolver(Type holderType)
    {
        var holder = Assert.IsType<StructType>(TypeProjector.CreateShell(holderType, holderType.Namespace!));
        Assert.True(TypeParameterProjector.Initialize(holder, holderType));
        var resolver = new AmbientTypeResolver(
            new Dictionary<string, DeclaredType> { [AmbientTypeResolver.BuildFQN(holderType)] = holder },
            new Dictionary<string, IMistType>
            {
                ["System.Int32"] = new StructType("Int32", "Standard", null, null, null),
                ["System.String"] = new ClassType("String", "Standard", null, null, null),
                ["System.Void"] = new StructType("Void", "Standard", null, null, null),
                ["System.ValueType"] = new ClassType("ValueType", "System", null, null, null),
            },
            new TypeInterner(), new DiagnosticBag());
        return (resolver, holder);
    }
}