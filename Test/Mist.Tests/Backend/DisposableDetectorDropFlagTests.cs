using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.InteropFixtures.DisposableDrop;
using LookalikeIDisposable = Mist.Tests.InteropFixtures.DisposableDrop.IDisposable;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DisposableDetectorDropFlagTests
{
    private static readonly Type[] Shelled =
    [
        typeof(System.IDisposable),
        typeof(LookalikeIDisposable),
        typeof(IReleasable),
        typeof(DirectlyDisposable),
        typeof(DirectlyDisposableStruct),
        typeof(DisposableThroughBaseClass),
        typeof(DisposableThroughGenericBase<>),
        typeof(DisposableThroughBaseClasses),
        typeof(DisposableBaseWithDrop),
        typeof(DisposableInheritingDrop),
        typeof(NeverDisposable),
        typeof(DisposableThroughInterface),
        typeof(DisposableThroughEnumerator),
        typeof(LookalikeDisposable),
    ];

    [Theory]
    [InlineData(typeof(DirectlyDisposable))]
    [InlineData(typeof(DirectlyDisposableStruct))]
    [InlineData(typeof(DisposableThroughBaseClass))]
    [InlineData(typeof(DisposableThroughBaseClasses))]
    [InlineData(typeof(DisposableThroughInterface))]
    [InlineData(typeof(DisposableThroughEnumerator))]
    public void AClrTypeImplementingSystemIDisposable_DropsThroughDispose(Type clrType)
    {
        var projected = Project(clrType);

        Assert.True(projected.HasDrop);
        Assert.True(projected.IsDisposableDrop);
    }

    [Theory]
    [InlineData(typeof(DisposableBaseWithDrop))]
    [InlineData(typeof(DisposableInheritingDrop))]
    public void AClrTypeInheritingIDisposable_KeepsItsPublicDrop(Type clrType)
    {
        var projected = Project(clrType);

        Assert.True(projected.HasDrop);
        Assert.False(projected.IsDisposableDrop);
    }

    [Fact]
    public void AClrTypeWithoutIDisposable_HasNoDrop()
    {
        var projected = Project(typeof(NeverDisposable));

        Assert.False(projected.HasDrop);
        Assert.False(projected.IsDisposableDrop);
    }

    [Fact]
    public void AnInterfaceNamedIDisposableOutsideSystem_IsNotADrop()
    {
        var projected = Project(typeof(LookalikeDisposable));

        Assert.Equal(nameof(System.IDisposable), Assert.Single(projected.BaseAbstractTypes).Name);
        Assert.False(projected.HasDrop);
        Assert.False(projected.IsDisposableDrop);
    }

    private static ConcreteType Project(Type clrType)
    {
        var shells = Shelled.ToDictionary(AmbientTypeResolver.BuildFQN, type => TypeProjector.CreateShell(type, type.Namespace!));
        var wellKnown = new Dictionary<string, IMistType>
        {
            ["System.Void"] = new StructType("Void", "Standard", null, null, null),
            ["System.Int32"] = new StructType("Int32", "Standard", null, null, null),
        };
        var resolver = new AmbientTypeResolver(shells, wellKnown, new TypeInterner(), new DiagnosticBag());
        var shell = Assert.IsAssignableFrom<ConcreteType>(shells[AmbientTypeResolver.BuildFQN(clrType)]);

        foreach(var type in Shelled)
        {
            var declared = Assert.IsAssignableFrom<MemberType>(shells[AmbientTypeResolver.BuildFQN(type)]);
            BaseTypeProjector.Project(declared, type, resolver);
            MethodProjector.Project(declared, type, resolver);
        }

        DisposableDetector.Apply(shell);
        return shell;
    }
}