using System.Reflection;
using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnreadablePropertyProjectionTests
{
    private static readonly Type Unreadable = new TypeWithUnreadableProperty(typeof(Sample));

    [Fact]
    public void AShellIsCreatedForATypeWithAPropertyWhoseSignatureCannotBeRead()
    {
        var shell = Assert.IsType<ClassType>(TypeProjector.CreateShell(Unreadable, "Probe"));

        Assert.Contains(nameof(Sample.Writer), shell.UnprojectedMemberNames);
        Assert.Contains(nameof(Sample.Count), shell.UnprojectedMemberNames);
    }

    [Fact]
    public void AnUnreadablePropertyIsWithheldAndItsSiblingProjected()
    {
        var shell = new ClassType("Sample", "Probe", null, null, null);
        var resolver = new AmbientTypeResolver([], new Dictionary<string, IMistType>
        {
            ["System.Int32"] = new StructType("Int32", "Standard", null, null, null),
        }, new TypeInterner(), new DiagnosticBag());

        PropertyProjector.Project(shell, Unreadable, resolver);
        IndexerProjector.Project(shell, Unreadable, resolver);

        Assert.Equal(nameof(Sample.Count), Assert.Single(shell.PropertiesList).Name);
        Assert.Empty(shell.IndexersList);
        var withheld = Assert.Single(shell.WithheldMembers);
        Assert.Equal((nameof(Sample.Writer), nameof(WithholdingReason.UnresolvableType)), (withheld.Member.Spelling, withheld.Reason.Token));
    }

    private sealed class Sample
    {
        public int Count { get; set; }

        public object? Writer { get; set; }
    }

    private sealed class TypeWithUnreadableProperty(Type type) : TypeDelegator(type)
    {
        public override MemberInfo[] GetMembers(BindingFlags bindingAttr)
        {
            return [.. typeImpl.GetMembers(bindingAttr).Select(member => member is PropertyInfo property ? Readable(property) : member)];
        }

        public override PropertyInfo[] GetProperties(BindingFlags bindingAttr)
        {
            return [.. typeImpl.GetProperties(bindingAttr).Select(Readable)];
        }

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return typeImpl.GetCustomAttributesData();
        }

        private static PropertyInfo Readable(PropertyInfo property)
        {
            return property.Name == nameof(Sample.Writer) ? new UnreadableProperty(property) : property;
        }
    }

    private sealed class UnreadableProperty(PropertyInfo property) : PropertyInfo
    {
        public override string Name => property.Name;

        public override Type? DeclaringType => property.DeclaringType;

        public override Type? ReflectedType => property.ReflectedType;

        public override Module Module => property.Module;

        public override int MetadataToken => property.MetadataToken;

        public override PropertyAttributes Attributes => property.Attributes;

        public override bool CanRead => property.CanRead;

        public override bool CanWrite => property.CanWrite;

        public override Type PropertyType => throw Failure();

        public override ParameterInfo[] GetIndexParameters()
        {
            throw Failure();
        }

        public override MethodInfo[] GetAccessors(bool nonPublic)
        {
            return property.GetAccessors(nonPublic);
        }

        public override MethodInfo? GetGetMethod(bool nonPublic)
        {
            return property.GetGetMethod(nonPublic);
        }

        public override MethodInfo? GetSetMethod(bool nonPublic)
        {
            return property.GetSetMethod(nonPublic);
        }

        public override object? GetValue(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? index, System.Globalization.CultureInfo? culture)
        {
            throw new NotSupportedException();
        }

        public override void SetValue(object? obj, object? value, BindingFlags invokeAttr, Binder? binder, object?[]? index, System.Globalization.CultureInfo? culture)
        {
            throw new NotSupportedException();
        }

        public override object[] GetCustomAttributes(bool inherit)
        {
            return property.GetCustomAttributes(inherit);
        }

        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            return property.GetCustomAttributes(attributeType, inherit);
        }

        public override bool IsDefined(Type attributeType, bool inherit)
        {
            return property.IsDefined(attributeType, inherit);
        }

        private static TypeLoadException Failure()
        {
            return new TypeLoadException("Signature metadata is unavailable.");
        }
    }
}