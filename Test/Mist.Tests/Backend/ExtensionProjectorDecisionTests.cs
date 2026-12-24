using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Model;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ExtensionProjectorDecisionTests
{
    private readonly ConstraintProjectionTestContext context = new();

    [Fact]
    public void OnlyPublicMarkedOrdinaryMethodsAreProjected()
    {
        var blocks = Project(typeof(ExtensionDecisionFixtures));

        Assert.Equal(
            [nameof(ExtensionDecisionFixtures.ByValue), nameof(ExtensionDecisionFixtures.ByReadonlyReference)],
            Names(blocks));
    }

    [Fact]
    public void ByReferenceReceiverExtendsTheTypeItRefersTo()
    {
        var blocks = Project(typeof(ExtensionDecisionFixtures));

        Assert.Equal(2, blocks.Count);
        Assert.All(blocks, block => Assert.Equal(nameof(ExtensionDecisionFixtures), block.CarrierName));
        Assert.All(blocks, block => Assert.Same(context.Aliases["System.Int32"], block.ResolvedReceiverType));
        Assert.Same(context.Aliases["System.Int32"], Assert.Single(context.Model.Namespaces[typeof(ExtensionDecisionFixtures).Namespace!].Extensions).Key);
    }

    [Fact]
    public void UnresolvableSignatureHidesOnlyItsOwnOverload()
    {
        var blocks = Project(typeof(ExtensionDecisionOverloads));

        var kept = Assert.Single(Assert.Single(blocks).MethodsList);
        Assert.Equal(nameof(ExtensionDecisionOverloads.Take), kept.Name);
        Assert.Same(context.Aliases["System.Int32"], Assert.Single(kept.ParametersList).Type);
    }

    [Fact]
    public void PointerAnywhereInTheSignatureHidesOnlyThatMethod()
    {
        var pointer = typeof(int).MakePointerType();

        var blocks = Project(new HandBuiltClass(
            new HandBuiltMethod("PointerReceiver", [pointer]),
            new HandBuiltMethod("PointerParameter", [typeof(int), pointer]),
            new HandBuiltMethod("PointerResult", () => [typeof(int)], () => pointer),
            new HandBuiltMethod("Kept", [typeof(int)])));

        Assert.Equal(["Kept"], Names(blocks));
    }

    [Fact]
    public void MarkedMethodWithoutAReceiverIsLeftOut()
    {
        var blocks = Project(new HandBuiltClass(
            new HandBuiltMethod("NoReceiver", []),
            new HandBuiltMethod("Kept", [typeof(int)])));

        Assert.Equal(["Kept"], Names(blocks));
    }

    [Fact]
    public void UnreadableMethodMetadataHidesOnlyThatMethod()
    {
        var blocks = Project(new HandBuiltClass(
            new HandBuiltMethod("UnreadableAttributes", [typeof(int)]) { Attribution = Unreadable<IList<CustomAttributeData>> },
            new HandBuiltMethod("UnreadableParameters", Unreadable<Type[]>, () => typeof(int)),
            new HandBuiltMethod("UnreadableResult", () => [typeof(int)], Unreadable<Type>),
            new HandBuiltMethod("Kept", [typeof(int)])));

        Assert.Equal(["Kept"], Names(blocks));
    }

    [Fact]
    public void UnreadableClassMetadataHidesOnlyThatClass()
    {
        var blocks = Project(
            new HandBuiltClass(new HandBuiltMethod("UnreadableAttributes", [typeof(int)])) { Attribution = Unreadable<IList<CustomAttributeData>> },
            new HandBuiltClass(Unreadable<MethodInfo[]>),
            new HandBuiltClass(new HandBuiltMethod("Kept", [typeof(int)])));

        Assert.Equal(["Kept"], Names(blocks));
    }

    [Fact]
    public void OnlyMarkedStaticClassesAreScanned()
    {
        var blocks = Project(
            new HandBuiltClass(new HandBuiltMethod("InSealedClass", [typeof(int)])) { Shape = TypeAttributes.Public | TypeAttributes.Sealed },
            new HandBuiltClass(new HandBuiltMethod("InAbstractClass", [typeof(int)])) { Shape = TypeAttributes.Public | TypeAttributes.Abstract },
            new HandBuiltClass(new HandBuiltMethod("InUnmarkedClass", [typeof(int)])) { Attribution = () => [] },
            new HandBuiltClass(new HandBuiltMethod("Kept", [typeof(int)])));

        Assert.Equal(["Kept"], Names(blocks));
    }

    [Fact]
    public void ClassOutsideAnyNamespaceRegistersInTheUnnamedOne()
    {
        var block = Assert.Single(Project(new HandBuiltClass(new HandBuiltMethod("Global", [typeof(int)])) { Home = null }));

        Assert.Equal("", block.NamespaceName);
        Assert.Equal([""], context.Model.Namespaces.Where(entry => entry.Value.Extensions.Count > 0).Select(entry => entry.Key));
    }

    private List<ExtensionBlock> Project(params Type[] classes)
    {
        var clrTypes = classes.Index().ToDictionary(entry => entry.Index.ToString(CultureInfo.InvariantCulture), entry => entry.Item);

        ExtensionProjector.ProjectExtensions(clrTypes, context.Resolver, context.Model);

        return [.. context.Model.Namespaces.Values.SelectMany(ns => ns.Extensions.Values).SelectMany(blocks => blocks)];
    }

    private static IEnumerable<string> Names(IEnumerable<ExtensionBlock> blocks)
    {
        return blocks.SelectMany(block => block.MethodsList).Select(method => method.Name);
    }

    private static T Unreadable<T>()
    {
        throw new TypeLoadException("Metadata is unavailable.");
    }

    private sealed class HandBuiltClass(Func<MethodInfo[]> methods) : TypeDelegator(typeof(ExtensionDecisionFixtures))
    {
        public HandBuiltClass(params MethodInfo[] methods) : this(() => methods)
        {
        }

        public TypeAttributes Shape { get; init; } = TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed;

        public Func<IList<CustomAttributeData>> Attribution { get; init; } = () => [new ExtensionMarker()];

        public string? Home { get; init; } = "HandBuilt";

        public override string? Namespace => Home;

        protected override TypeAttributes GetAttributeFlagsImpl()
        {
            return Shape;
        }

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return Attribution();
        }

        public override MethodInfo[] GetMethods(BindingFlags bindingAttr)
        {
            return methods();
        }
    }

    private sealed class HandBuiltMethod(string name, Func<Type[]> parameters, Func<Type> result) : MethodInfo
    {
        public HandBuiltMethod(string name, Type[] parameters) : this(name, () => parameters, () => typeof(int))
        {
        }

        public Func<IList<CustomAttributeData>> Attribution { get; init; } = () => [new ExtensionMarker()];

        public override string Name => name;

        public override MethodAttributes Attributes => MethodAttributes.Public | MethodAttributes.Static;

        public override Type ReturnType => result();

        public override ParameterInfo ReturnParameter => new HandBuiltParameter(result());

        public override Type? DeclaringType => null;

        public override Type? ReflectedType => null;

        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();

        public override ICustomAttributeProvider ReturnTypeCustomAttributes => ReturnParameter;

        public override ParameterInfo[] GetParameters()
        {
            return [.. parameters().Select(type => new HandBuiltParameter(type))];
        }

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return Attribution();
        }

        public override MethodInfo GetBaseDefinition()
        {
            return this;
        }

        public override MethodImplAttributes GetMethodImplementationFlags()
        {
            return MethodImplAttributes.IL;
        }

        public override object[] GetCustomAttributes(bool inherit)
        {
            return [];
        }

        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            return [];
        }

        public override bool IsDefined(Type attributeType, bool inherit)
        {
            return false;
        }

        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class HandBuiltParameter(Type type) : ParameterInfo
    {
        public override Type ParameterType => type;

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return [];
        }
    }

    private sealed class ExtensionMarker : CustomAttributeData
    {
        public override Type AttributeType => typeof(ExtensionAttribute);

        public override IList<CustomAttributeTypedArgument> ConstructorArguments => [];
    }
}

public static class ExtensionDecisionFixtures
{
    public static int ByValue(this int source)
    {
        return source;
    }

    public static int ByReadonlyReference(this in int source)
    {
        return source;
    }

    public static int Unmarked(int source)
    {
        return source;
    }

    [SpecialName]
    public static int Accessor(this int source)
    {
        return source;
    }

    internal static int NonPublic(this int source)
    {
        return source;
    }
}

public static class ExtensionDecisionOverloads
{
    public static int Take(this int source, int other)
    {
        return source + other;
    }

    public static int Take(this int source, ExtensionDecisionUnprojected other)
    {
        _ = other;

        return source;
    }

    public static ExtensionDecisionUnprojected Take(this int source)
    {
        _ = source;

        return new ExtensionDecisionUnprojected();
    }
}

public sealed class ExtensionDecisionUnprojected;