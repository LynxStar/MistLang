using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AmbientExtensionRefReturnTests
{
    [Theory]
    [InlineData(nameof(RefExtensions.At), true, false)]
    [InlineData(nameof(RefExtensions.Peek), true, true)]
    [InlineData(nameof(RefExtensions.First), false, false)]
    public void AProjectedExtensionMethodKeepsHowItReturnsItsResult(string name, bool isRef, bool returnsReadonlyRef)
    {
        var method = Projected(name);

        Assert.Equal((isRef, returnsReadonlyRef), (method.Modifiers.IsRef, method.Modifiers.ReturnsReadonlyRef));
    }

    [Theory]
    [InlineData(nameof(RefExtensions.At), false, ByRefDirection.None)]
    [InlineData(nameof(RefExtensions.ByRef), true, ByRefDirection.Ref)]
    [InlineData(nameof(RefExtensions.ByIn), true, ByRefDirection.In)]
    [InlineData(nameof(RefExtensions.ByRefReadonly), true, ByRefDirection.In)]
    [InlineData(nameof(RefExtensions.ByGenericRef), true, ByRefDirection.Ref)]
    public void AProjectedExtensionMethodKeepsHowItTakesItsReceiver(string name, bool isRef, ByRefDirection direction)
    {
        var receiver = Projected(name).ClrReceiver;

        Assert.Equal((isRef, direction), (receiver?.IsRef, receiver?.Direction));
    }

    private static Method Projected(string name)
    {
        var context = new ConstraintProjectionTestContext(typeof(RefExtensions));

        ExtensionProjector.ProjectExtensions(context.ClrTypes, context.Resolver, context.Model);

        return context.Model.GetOrAddNamespace(typeof(RefExtensions).Namespace!).Extensions.Values
            .SelectMany(blocks => blocks)
            .SelectMany(block => block.MethodsList)
            .Single(method => method.Name == name);
    }
}

internal static class RefExtensions
{
    public static ref int At(this int[] source)
    {
        return ref source[0];
    }

    public static ref readonly int Peek(this int[] source)
    {
        return ref source[0];
    }

    public static int First(this int[] source)
    {
        return source[0];
    }

    public static ref int ByRef(this ref int source)
    {
        return ref source;
    }

    public static ref readonly int ByIn(this in int source)
    {
        return ref source;
    }

    public static ref readonly int ByRefReadonly(this ref readonly int source)
    {
        return ref source;
    }

    public static ref T ByGenericRef<T>(this ref T source)
        where T : struct
    {
        return ref source;
    }
}