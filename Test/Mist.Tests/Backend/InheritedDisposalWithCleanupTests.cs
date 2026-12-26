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

        Assert.Matches(@"finally\s*\{\s*MistContext\.Pop<[^>]+>\(\);\s*\(\(System\.IDisposable\?\)\w+\)\?\.Dispose\(\);", emitted);
        _ = Assert.Single(emitted.Split('\n'), line => line.Contains(".Dispose()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Drop")]
    [InlineData("Dispose")]
    public void ADeclaredCleanupMethodKeepsItsExistingWithBehavior(string method)
    {
        var type = Derived();
        type.MethodsList.Add(new Method(method, f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
        });

        var emitted = Emitted(HandBuiltModel.Block(With(Made(type), HandBuiltModel.Block())));

        Assert.DoesNotContain(".Dispose()", emitted, StringComparison.Ordinal);
        Assert.Equal(method == "Drop", emitted.Contains(".Drop()", StringComparison.Ordinal));
    }

    [Fact]
    public void AnExistingSynthesizedDropRunsBeforeInheritedDisposal()
    {
        var type = Derived();
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.FieldsList.Add(new Field("Held", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = type });

        var emitted = Emitted(HandBuiltModel.Block(With(Made(type), HandBuiltModel.Block())));

        Assert.Matches(@"try\s*\{\s*\w+\.Drop\(\);\s*\}\s*finally\s*\{\s*\(\(System\.IDisposable\?\)\w+\)\?\.Dispose\(\);", emitted);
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