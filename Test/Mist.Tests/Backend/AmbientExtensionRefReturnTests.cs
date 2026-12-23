using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AReceiverOfAModuleWithoutRefSafetyRulesIsNotHeldByTheResult(bool withoutRules, bool isScoped)
    {
        var method = Projected(nameof(RefExtensions.Read), withoutRules ? WithoutRules() : typeof(RefExtensions));

        Assert.Equal(isScoped, method.ClrReceiver?.IsScoped);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AParameterOfAModuleWithoutRefSafetyRulesIsNotHeldByTheResult(bool withoutRules, bool isScoped)
    {
        var parameter = (withoutRules ? WithoutRules() : typeof(RefExtensions)).GetMethod(nameof(RefExtensions.Read))!.GetParameters().Single();

        Assert.Equal(isScoped, ParameterProjector.BuildModifier(parameter).IsScoped);
    }

    private static Type WithoutRules()
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Older"), AssemblyBuilderAccess.Run).DefineDynamicModule("Older");
        var extension = new CustomAttributeBuilder(typeof(ExtensionAttribute).GetConstructor([])!, []);
        var holder = module.DefineType("Older.Extensions", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        holder.SetCustomAttribute(extension);
        var read = holder.DefineMethod(nameof(RefExtensions.Read), MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int).MakeByRefType()]);
        read.SetCustomAttribute(extension);
        _ = read.DefineParameter(1, ParameterAttributes.None, "source");
        var body = read.GetILGenerator();
        body.Emit(OpCodes.Ldc_I4_0);
        body.Emit(OpCodes.Ret);
        return holder.CreateType();
    }

    private static Method Projected(string name, Type? declaring = null)
    {
        declaring ??= typeof(RefExtensions);
        var context = new ConstraintProjectionTestContext(declaring);

        ExtensionProjector.ProjectExtensions(context.ClrTypes, context.Resolver, context.Model);

        return context.Model.GetOrAddNamespace(declaring.Namespace!).Extensions.Values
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

    public static int Read(this ref int source)
    {
        return source;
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