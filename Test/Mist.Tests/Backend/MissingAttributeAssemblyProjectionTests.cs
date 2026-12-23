using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MissingAttributeAssemblyProjectionTests : IDisposable
{
    private const TypeAttributes Class = TypeAttributes.Public | TypeAttributes.Class;
    private const TypeAttributes Struct = TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout;
    private const TypeAttributes Interface = TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract;
    private const MethodAttributes Static = MethodAttributes.Public | MethodAttributes.Static;

    private static readonly byte[] Library = Build();

    private readonly MetadataLoadContext metadata = AmbientProviderTestHelper.RuntimeResolvingContext();
    private readonly Assembly assembly;

    public MissingAttributeAssemblyProjectionTests()
    {
        assembly = metadata.LoadFromStream(new MemoryStream(Library));
    }

    public void Dispose()
    {
        metadata.Dispose();
    }

    [Theory]
    [InlineData("Probe.Box`1", typeof(ClassType))]
    [InlineData("Probe.Cell`1", typeof(StructType))]
    [InlineData("Probe.IGet`1", typeof(AbstractType))]
    [InlineData("Probe.Turn`1", typeof(ClassType))]
    [InlineData("Probe.Outer`1+Inner`1", typeof(ClassType))]
    public void ATypeIsProjectedAndClrCodeMayConstructItsArgument(string name, Type kind)
    {
        var clrType = assembly.GetType(name)!;
        var context = new ConstraintProjectionTestContext(clrType);

        context.Project();

        var projected = context.Type(clrType);
        Assert.IsType(kind, projected);
        var parameter = Assert.Single(projected.TypeParametersList);
        Assert.True(parameter.ClrConstructs);
        Assert.True(parameter.ClrMaySkipConstructor);
        Assert.Empty(context.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("OnParameter", true, true)]
    [InlineData("BesideAReadable", true, true)]
    [InlineData("OnMethod", true, true)]
    [InlineData("ReadableConstructs", true, false)]
    [InlineData("ReadableOther", false, false)]
    public void AMethodIsProjectedAndOnlyAnUnreadableAttributeStandsForEveryAnnotation(string name, bool constructs, bool maySkip)
    {
        var parameter = Assert.Single(Projected(name).TypeParametersList);

        Assert.Equal(constructs, parameter.ClrConstructs);
        Assert.Equal(maySkip, parameter.ClrMaySkipConstructor);
    }

    [Theory]
    [InlineData("OnMethod", true, false)]
    [InlineData("OnValue", false, true)]
    [InlineData("ReadableOther", false, false)]
    public void AMethodAndItsParametersSayWhetherAnAttributeWasHidden(string name, bool method, bool parameter)
    {
        var projected = Projected(name);

        Assert.Equal(method, projected.ClrHidesAttribute);
        Assert.Equal(parameter, Assert.Single(projected.ParametersList).ClrHidesAttribute);
    }

    private Method Projected(string name)
    {
        var library = assembly.GetType("Probe.Lib")!;
        var context = new ConstraintProjectionTestContext(library);

        var projected = MethodProjector.Judge(library.GetMethod(name)!, HandBuiltModel.Class("Lib"), trusted: null, context.Resolver, out var withheld);

        Assert.Null(withheld);
        return Assert.IsType<Method>(projected);
    }

    private static byte[] Build()
    {
        var marks = new PersistedAssemblyBuilder(new AssemblyName("Marks"), typeof(object).Assembly).DefineDynamicModule("Marks");
        var markType = marks.DefineType("Marks.MarkAttribute", Class, typeof(Attribute));
        var constructor = markType.DefineDefaultConstructor(MethodAttributes.Public);
        _ = markType.CreateType();
        var mark = new CustomAttributeBuilder(constructor, []);
        var other = new CustomAttributeBuilder(typeof(ObsoleteAttribute).GetConstructor([])!, []);
        var constructs = new CustomAttributeBuilder(
            typeof(DynamicallyAccessedMembersAttribute).GetConstructors()[0], [DynamicallyAccessedMemberTypes.PublicParameterlessConstructor]);

        var library = new PersistedAssemblyBuilder(new AssemblyName("Lib"), typeof(object).Assembly);
        var module = library.DefineDynamicModule("Lib");
        Generic(module.DefineType("Probe.Box`1", Class, typeof(object)), mark);
        Generic(module.DefineType("Probe.Cell`1", Struct, typeof(ValueType)), mark);
        Generic(module.DefineType("Probe.IGet`1", Interface), mark);
        var turn = module.DefineType("Probe.Turn`1", Class | TypeAttributes.Sealed, typeof(MulticastDelegate));
        turn.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(object), typeof(nint)])
            .SetImplementationFlags(MethodImplAttributes.Runtime);
        turn.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), []).SetImplementationFlags(MethodImplAttributes.Runtime);
        Generic(turn, mark);
        var outer = module.DefineType("Probe.Outer`1", Class, typeof(object));
        _ = outer.DefineGenericParameters("T");
        var inner = outer.DefineNestedType("Inner`1", TypeAttributes.NestedPublic, typeof(object));
        inner.DefineGenericParameters("T", "U")[1].SetCustomAttribute(mark);
        _ = outer.CreateType();
        _ = inner.CreateType();

        var lib = module.DefineType("Probe.Lib", Class, typeof(object));
        Method(lib, "OnParameter", null, mark);
        Method(lib, "BesideAReadable", null, constructs, mark);
        Method(lib, "OnMethod", mark);
        Method(lib, "ReadableConstructs", null, constructs);
        Method(lib, "ReadableOther", other, other);
        var onValue = lib.DefineMethod("OnValue", Static, typeof(void), [typeof(object)]);
        onValue.DefineParameter(1, ParameterAttributes.None, "value").SetCustomAttribute(mark);
        onValue.GetILGenerator().Emit(OpCodes.Ret);
        _ = lib.CreateType();

        using var stream = new MemoryStream();
        library.Save(stream);
        return stream.ToArray();
    }

    private static void Generic(TypeBuilder type, CustomAttributeBuilder attribute)
    {
        type.DefineGenericParameters("T")[0].SetCustomAttribute(attribute);
        _ = type.CreateType();
    }

    private static void Method(TypeBuilder host, string name, CustomAttributeBuilder? onMethod, params CustomAttributeBuilder[] onParameter)
    {
        var method = host.DefineMethod(name, Static);
        var parameter = method.DefineGenericParameters("T")[0];
        method.SetReturnType(typeof(void));
        method.SetParameters(parameter);
        method.GetILGenerator().Emit(OpCodes.Ret);

        foreach(var attribute in onParameter)
        {
            parameter.SetCustomAttribute(attribute);
        }

        if(onMethod is not null)
        {
            method.SetCustomAttribute(onMethod);
        }
    }
}