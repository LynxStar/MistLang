using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedDisposalWithCleanupTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("local", false)]
    [InlineData("expression", false)]
    [InlineData("binding", false)]
    [InlineData("local", true)]
    public void AnInstallationDisposesThroughTheInheritedClrInterface(string form, bool grandchild)
    {
        var type = Derived();
        if(grandchild)
        {
            type = MistClass("Leaf", type);
        }

        var local = f.Local("resource", type);
        var body = form == "local"
            ? HandBuiltModel.Block(Declare(local, Made(type)), With(Ref(local), HandBuiltModel.Block()))
            : HandBuiltModel.Block(With(Made(type), HandBuiltModel.Block(), form == "binding" ? local : null));

        var emitted = Emitted(body);

        Assert.Matches(@"finally\s*\{\s*MistContext\.Pop<[^>]+>\(\);\s*\w+\?\.ǀDisposeInWith\(\);", emitted);
        _ = Assert.Single(emitted.Split('\n'), line => line.Contains(".ǀDisposeInWith()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Drop")]
    [InlineData("Dispose")]
    public void ADeclaredCleanupMethodKeepsItsExistingWithBehavior(string method)
    {
        var type = Derived();
        DeclareCleanup(type, method);

        var emitted = Emitted(HandBuiltModel.Block(With(Made(type), HandBuiltModel.Block())));

        Assert.DoesNotContain(".ǀDisposeInWith()", emitted, StringComparison.Ordinal);
        Assert.Equal(method == "Drop", emitted.Contains(".Drop()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Drop")]
    [InlineData("Dispose")]
    public void ManualCleanupInASubclassOverridesTheBaseInstallationMember(string method)
    {
        var type = Derived();
        type.DropsInSubclass = method == "Drop";
        var leaf = MistClass("Leaf", type);
        DeclareCleanup(leaf, method);

        var emitted = Emitted(HandBuiltModel.Block(With(Made(type), HandBuiltModel.Block())));

        Assert.Contains("internal virtual void ǀDisposeInWith() => ((System.IDisposable)this).Dispose();", EmitType(type), StringComparison.Ordinal);
        Assert.Contains("internal override void ǀDisposeInWith() { }", EmitType(leaf), StringComparison.Ordinal);
        Assert.Contains("?.ǀDisposeInWith();", emitted, StringComparison.Ordinal);
        Assert.Equal(method == "Drop", emitted.Contains(".Drop()", StringComparison.Ordinal));
        if(method == "Drop")
        {
            Assert.Matches(@"try\s*\{\s*\w+\.Drop\(\);\s*\}\s*finally\s*\{\s*\w+\?\.ǀDisposeInWith\(\);", emitted);
        }
    }

    [Fact]
    public void OptionalInstallationOnlyDisposesAPresentValue()
    {
        var local = f.Local("optional", f.Optional(Derived()));
        var emitted = Emitted(HandBuiltModel.Block(With(Ref(local), HandBuiltModel.Block())));

        Assert.Matches(@"\w+\?\.ǀDisposeInWith\(\);", emitted);
    }

    [Fact]
    public void UnionInstallationDisposesOnlyTheMatchingTagAndKeepsExistingRelease()
    {
        var type = Derived();
        var union = new UnionType([type, f.Shared]);
        var local = f.Local("choice", union);

        var emitted = Emitted(HandBuiltModel.Block(With(Ref(local), HandBuiltModel.Block())));

        Assert.Matches(@"try\s*\{\s*\w+\.Drop\(\);\s*\}\s*finally\s*\{\s*if \((\w+)\.IsResource\) \{ \1\.AsResource\?\.ǀDisposeInWith\(\);", emitted);
    }

    private void DeclareCleanup(ClassType type, string name)
    {
        type.MethodsList.Add(new Method(name, f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(),
        });
    }

    private static string EmitType(ClassType type)
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return writer.ToString();
    }

    private ClassType Derived()
    {
        var native = HandBuiltModel.Class("Native");
        native.Assembly = MistAssembly.Ambient;
        native.IsDisposableDrop = true;
        return MistClass("Resource", native);
    }

    private ClassType MistClass(string name, ClassType native)
    {
        var type = HandBuiltModel.Class(name, native);
        type.Assembly = f.Model.Model.AddSelfAssembly(name, isLibrary: true);
        return type;
    }
}