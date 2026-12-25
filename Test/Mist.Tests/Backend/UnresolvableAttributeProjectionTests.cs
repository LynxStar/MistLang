using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnresolvableAttributeProjectionTests
{
    [Theory]
    [InlineData(typeof(IsReadOnlyAttribute), true)]
    [InlineData(typeof(ObsoleteAttribute), false)]
    public void AMethodIsProjectedWithTheMarkersThatResolve(Type sibling, bool isReadonly)
    {
        var owner = HandBuiltModel.Struct(nameof(Sample));

        var projected = MethodProjector.Judge(new MarkedMethod(sibling), owner, trusted: null, Resolver(), out var withheld);

        Assert.Null(withheld);
        Assert.Equal(isReadonly, Assert.IsType<Method>(projected).Modifiers.IsReadonly);
    }

    [Theory]
    [InlineData(typeof(IsReadOnlyAttribute), true)]
    [InlineData(typeof(ObsoleteAttribute), false)]
    public void ATypeShellIsCreatedWithTheMarkersThatResolve(Type sibling, bool isReadonly)
    {
        var shell = Assert.IsType<StructType>(TypeProjector.CreateShell(new MarkedType(sibling), "Probe"));

        Assert.Equal(isReadonly, shell.IsReadonly);
        Assert.False(shell.HasRequiredMembers);
    }

    [Theory]
    [InlineData(typeof(InlineArrayAttribute), false)]
    [InlineData(typeof(ObsoleteAttribute), true)]
    public void StorageIsCompleteUnlessAMarkerThatResolvesSaysOtherwise(Type sibling, bool isComplete)
    {
        var shell = Assert.IsType<StructType>(TypeProjector.CreateShell(typeof(Sample), "Probe"));

        StorageProjector.Project(shell, new MarkedType(sibling), Resolver());

        Assert.Equal(isComplete, shell.ImportedStorage!.IsComplete);
        Assert.Equal(nameof(Sample.Value), Assert.Single(shell.ImportedStorage.Fields).Name);
    }

    [Theory]
    [InlineData(typeof(ScopedRefAttribute), true)]
    [InlineData(typeof(ObsoleteAttribute), false)]
    public void AByRefParameterIsProjectedWithTheMarkersThatResolve(Type sibling, bool isScoped)
    {
        var projected = ParameterProjector.Project([new MarkedByRefParameter(sibling)], HandBuiltModel.Struct(nameof(Sample)).Scope, Resolver());

        Assert.Equal((true, isScoped), (Assert.Single(projected!).Modifier.IsRef, projected![0].Modifier.IsScoped));
    }

    [Fact]
    public void AMarkerFailureThatIsNotAboutMetadataPropagates()
    {
        _ = Assert.Throws<InvalidOperationException>(() =>
            ClrAttributes.Contain([new Marker(() => throw new InvalidOperationException())], "System.ObsoleteAttribute"));
    }

    private static AmbientTypeResolver Resolver()
    {
        var built = new HandBuiltModel();
        return new AmbientTypeResolver(
            [], new Dictionary<string, IMistType> { ["System.Int32"] = built.Type("Int32") }, built.Interner, new DiagnosticBag());
    }

    private static CustomAttributeData[] Beside(Type sibling)
    {
        return [new Marker(() => throw new FileNotFoundException("Missing attribute assembly")), new Marker(() => sibling)];
    }

    private struct Sample(int value)
    {
        public int Value = value;

        public int Read()
        {
            return Value;
        }
    }

    private sealed class Marker(Func<Type> type) : CustomAttributeData
    {
        public override Type AttributeType => type();

        public override IList<CustomAttributeTypedArgument> ConstructorArguments => [];

        public override IList<CustomAttributeNamedArgument> NamedArguments => [];
    }

    private sealed class MarkedByRefParameter(Type sibling) : ParameterInfo
    {
        public override Type ParameterType => typeof(int).MakeByRefType();

        public override string Name => "x";

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return Beside(sibling);
        }

        public override Type[] GetRequiredCustomModifiers()
        {
            return [];
        }
    }

    private sealed class MarkedType(Type sibling) : TypeDelegator(typeof(Sample))
    {
        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return Beside(sibling);
        }
    }

    private sealed class MarkedMethod(Type sibling) : MethodInfo
    {
        private readonly MethodInfo method = typeof(Sample).GetMethod(nameof(Sample.Read))!;

        public override string Name => method.Name;

        public override Type? DeclaringType => method.DeclaringType;

        public override Type? ReflectedType => method.ReflectedType;

        public override Module Module => method.Module;

        public override int MetadataToken => method.MetadataToken;

        public override MethodAttributes Attributes => method.Attributes;

        public override RuntimeMethodHandle MethodHandle => method.MethodHandle;

        public override Type ReturnType => method.ReturnType;

        public override ParameterInfo ReturnParameter => method.ReturnParameter;

        public override ICustomAttributeProvider ReturnTypeCustomAttributes => method.ReturnTypeCustomAttributes;

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return Beside(sibling);
        }

        public override ParameterInfo[] GetParameters()
        {
            return method.GetParameters();
        }

        public override MethodInfo GetBaseDefinition()
        {
            return method.GetBaseDefinition();
        }

        public override MethodImplAttributes GetMethodImplementationFlags()
        {
            return method.GetMethodImplementationFlags();
        }

        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            throw new NotSupportedException();
        }

        public override object[] GetCustomAttributes(bool inherit)
        {
            throw new NotSupportedException();
        }

        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            throw new NotSupportedException();
        }

        public override bool IsDefined(Type attributeType, bool inherit)
        {
            throw new NotSupportedException();
        }
    }
}