using Mist.Backends.CSharpTranspiler.AmbientProvider;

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
        var context = new ConstraintProjectionTestContext(typeof(RefExtensions));

        ExtensionProjector.ProjectExtensions(context.ClrTypes, context.Resolver, context.Model);

        var method = context.Model.GetOrAddNamespace(typeof(RefExtensions).Namespace!).Extensions.Values
            .SelectMany(blocks => blocks)
            .SelectMany(block => block.MethodsList)
            .Single(method => method.Name == name);
        Assert.Equal((isRef, returnsReadonlyRef), (method.Modifiers.IsRef, method.Modifiers.ReturnsReadonlyRef));
    }
}

public static class RefExtensions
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
}