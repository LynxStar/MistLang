using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// A copy of a copyable source (newtypes Requirement 4.4) reaches only per-value storage. An UnsafeAccessor
// naming a static field or the backing field of a property that has none compiles, and throws only when
// the conversion runs, so the accessor names are the assertion.
public sealed class CloneCopyEmissionDecisionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AClassCopy_ReachesItsInstanceStorageAndNothingStaticOrComputed()
    {
        var emitted = EmitCopy(Class("Gauge"), Class("Dial"));

        AssertOnlyInstanceStorage(emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStructCopy_ReachesItsInstanceStorageAndNothingStaticOrComputed()
    {
        var emitted = EmitCopy(Struct("Gauge"), Struct("Dial"));

        AssertOnlyInstanceStorage(emitted);
    }

    private static void AssertOnlyInstanceStorage(Emitted emitted)
    {
        Assert.Contains("Name = \"reading\")]", emitted.Accessors, StringComparison.Ordinal);
        Assert.Contains("Name = \"<Held>k__BackingField\")]", emitted.Accessors, StringComparison.Ordinal);
        Assert.DoesNotContain("made", emitted.Accessors, StringComparison.Ordinal);
        Assert.DoesNotContain("Shared", emitted.Accessors, StringComparison.Ordinal);
        Assert.DoesNotContain("Doubled", emitted.Accessors, StringComparison.Ordinal);
        Assert.DoesNotContain("Sink", emitted.Accessors, StringComparison.Ordinal);

        var copies = emitted.Body.Split(["\r\n", "\n"], StringSplitOptions.None)
            .Where(line => line.Contains("copy) = ", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(2, copies.Count);
        _ = Assert.Single(copies, line => line.Contains("_reading(", StringComparison.Ordinal));
        _ = Assert.Single(copies, line => line.Contains("_Held_BackingField(", StringComparison.Ordinal));
    }

    private Emitted EmitCopy(ConcreteType source, ConcreteType clone)
    {
        foreach(var owner in new[] { source, clone })
        {
            var integer = built.Type("Int32");
            owner.FieldsList.Add(Field(owner, "reading", integer, isStatic: false));
            owner.FieldsList.Add(Field(owner, "made", integer, isStatic: true));
            owner.PropertiesList.Add(Property(owner, "Held", integer, isStatic: false,
                getter: new PropertyAccessor { IsAuto = true }, setter: null));
            owner.PropertiesList.Add(Property(owner, "Shared", integer, isStatic: true,
                getter: new PropertyAccessor { IsAuto = true }, setter: new PropertyAccessor { IsAuto = true }));
            owner.PropertiesList.Add(Property(owner, "Doubled", integer, isStatic: false,
                getter: new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(integer, 2) }, setter: null));
            owner.PropertiesList.Add(Property(owner, "Sink", integer, isStatic: false,
                getter: null, setter: new PropertyAccessor { Body = HandBuiltModel.Block() }));
        }

        clone.CloneSource = source;
        clone.CloneSourceType = source;
        var conversion = new CastOperator(source, new Parameter("value", clone), true, Public with { IsStatic = true })
        {
            CopiesClone = true,
            DeclaringType = clone,
        };
        var diagnostics = new DiagnosticBag();
        var body = new CSharpWriter();
        var accessors = new CSharpWriter();

        CloneCopyEmitter.EmitBody(conversion, body, diagnostics);
        CloneCopyEmitter.EmitAccessors(clone, accessors, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());

        return new Emitted(body.ToString(), accessors.ToString());
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, bool isStatic)
    {
        return new Field(name, type, OwnershipKind.Unrestricted,
            new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = isStatic })
        {
            DeclaringType = owner,
        };
    }

    private static Property Property(ConcreteType owner, string name, IMistType type, bool isStatic,
        PropertyAccessor? getter, PropertyAccessor? setter)
    {
        return new Property(name, type, Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = getter,
            Setter = setter,
        };
    }

    private static StructType Struct(string name)
    {
        return new StructType(name, "Probe", null, null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = Source,
            Modifiers = Public,
        };
    }

    private static ClassType Class(string name)
    {
        return new ClassType(name, "Probe", null, null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Assembly = Source,
            Modifiers = Public with { IsReadonly = true },
        };
    }

    private sealed record Emitted(string Body, string Accessors);
}