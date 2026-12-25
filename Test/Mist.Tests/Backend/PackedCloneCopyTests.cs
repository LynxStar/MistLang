using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedCloneCopyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void CopiesUsePackedAccessorsForPackedStorageInBothDirections(bool intoClone, bool group, bool inherited)
    {
        var built = new HandBuiltModel();
        var source = HandBuiltModel.Struct("Source");
        var clone = HandBuiltModel.Struct("Clone");
        clone.CloneSource = source;
        clone.CloneSourceType = source;
        foreach(var owner in new[] { source, clone })
        {
            var field = new Field("Value", built.Type("Byte"), default, default) { DeclaringType = owner };
            var propertyOwner = inherited ? HandBuiltModel.Struct("Ancestor") : owner;
            var property = new Property("Held", built.Type("Byte"), default)
            {
                DeclaringType = propertyOwner,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            owner.FieldsList.Add(field);
            if(inherited)
            {
                propertyOwner.PropertiesList.Add(property);
                owner.BaseType = propertyOwner;
            }
            else
            {
                owner.PropertiesList.Add(property);
            }

            var region = new PackedRegion(HandBuiltModel.Node(), !group, null, null);
            region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
            region.Entries.Add(new PackedEntry(property, 0, HandBuiltModel.Node()));
            owner.PackedRegions.Add(region);
        }

        var conversion = new CastOperator(intoClone ? clone : source, new Parameter("value", intoClone ? source : clone), false, default)
        {
            DeclaringType = clone,
            CopiesClone = true,
        };
        var diagnostics = new DiagnosticBag();
        var body = new CSharpWriter();
        var accessors = new CSharpWriter();

        CloneCopyEmitter.EmitBody(conversion, body, diagnostics);
        CloneCopyEmitter.EmitAccessors(clone, accessors, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(".Method, Name = \"get_Value\"", accessors.ToString(), StringComparison.Ordinal);
        Assert.Contains(".Method, Name = \"set_Held\"", accessors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(".Field", accessors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("k__BackingField", accessors.ToString(), StringComparison.Ordinal);
        Assert.Contains("_Set(ref copy, ", body.ToString(), StringComparison.Ordinal);
        Assert.Contains("_Get(ref value)", body.ToString(), StringComparison.Ordinal);
    }
}