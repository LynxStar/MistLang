using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Dropping a class value releases every droppable field of its runtime type exactly once whatever the static type of the
/// slot holding it, so the drops of a class hierarchy dispatch on the receiver: the topmost is virtual, an empty one where only
/// a subclass has something to release, each below it overrides and ends with its base's, a declared drop included, and a
/// hierarchy whose drops cannot share one signature is refused.
/// </summary>
[Trait("Tier", "1")]
public sealed class DropDispatchTests
{
    private readonly LifetimeFragments f = new();
    private readonly CompilationUnit unit = new() { SourcePath = "hand-built.mist" };

    public DropDispatchTests()
    {
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
    }

    [Theory]
    [InlineData(true, "virtual ", "override ")]
    [InlineData(false, "", "new ")]
    public void TheDropsOfAHierarchyDispatchOnTheReceiverWhereItsSubclassesAreKnown(bool known, string root, string below)
    {
        var parent = Linear("Parent", withField: true);
        var child = Linear("Child", withField: true, parent);

        using(known ? CloneDemand.Enter(f.Model.Model) : null)
        {
            Assert.Equal(root, DropInsertion.DropModifier(parent));
            Assert.Equal(below, DropInsertion.DropModifier(child));
            Assert.Matches($@"public {below}void Drop\(\)\s*\{{\s*this\.Child_Held\.Drop\(\);\s*base\.Drop\(\);\s*\}}", Synthesized(child));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABaseWithNothingToReleaseDropsVirtuallyOnlyWhenASubclassHasSomething(bool extended)
    {
        var parent = Linear("Parent", withField: false);
        _ = Linear("Child", withField: extended, parent);

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Equal(extended, DropInsertion.SynthesizesDrop(parent));
            Assert.Equal(extended ? "Drop" : null, DropInsertion.ExitAction(parent));
            if(extended)
            {
                Assert.Matches(@"^public virtual void Drop\(\)\s*\{\s*\}$", Synthesized(parent));
            }
        }
    }

    [Fact]
    public void ASealedClassWithNoSubclassKeepsAPlainDrop()
    {
        var alone = Linear("Alone", withField: true);
        alone.Modifiers = alone.Modifiers with { IsSealed = true };

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Equal("", DropInsertion.DropModifier(alone));
        }
    }

    [Fact]
    public void ADeclaredDropBelowABaseDropOverridesItAndEndsWithIt()
    {
        var parent = Linear("Parent", withField: true);
        var child = Linear("Child", withField: false, parent);
        var drop = new Method("Drop", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = child,
            Body = HandBuiltModel.Block(new ExpressionStatement(f.Call(f.Peek, f.New(1)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        child.MethodsList.Add(drop);
        var writer = new CSharpWriter();

        using(CloneDemand.Enter(f.Model.Model))
        {
            BodyEmitter.ResetTemporaries();
            MethodEmitter.Emit(drop, emitReadonly: false, writer, new DiagnosticBag(), child);
        }

        Assert.Matches(@"public override void Drop\(\)\s*\{\s*try\s*\{[\s\S]*Sink\.Peek\([\s\S]*\}\s*finally\s*\{\s*base\.Drop\(\);\s*\}\s*\}", writer.ToString());
    }

    [Theory]
    [InlineData("the base returns a value", true)]
    [InlineData("the subclass returns a value", true)]
    [InlineData("both return nothing", false)]
    [InlineData("the subclass has nothing of its own", false)]
    public void AHierarchyWhoseDropsCannotShareASignatureIsRefusedAtTheSubclass(string shape, bool refused)
    {
        var parent = Linear("Parent", withField: true);
        var child = Linear("Child", withField: shape != "the subclass has nothing of its own", parent);
        if(shape == "the base returns a value")
        {
            parent.MethodsList.Add(new Method("Drop", f.Token, [], default) { DeclaringType = parent });
        }
        else if(shape == "the subclass returns a value")
        {
            child.MethodsList.Add(new Method("Drop", f.Token, [], default) { DeclaringType = child });
        }

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Same(refused ? parent : null, DropInsertion.UnsharedDrop(child));
        }
    }

    private ClassType Linear(string name, bool withField, ClassType? parent = null)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        type.BaseType = parent;
        if(withField)
        {
            type.FieldsList.Add(new Field($"{name}_Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = type });
        }

        unit.Types.Add(type);
        return type;
    }

    private static string Synthesized(ClassType type)
    {
        var writer = new CSharpWriter();
        var any = false;
        DropEmitter.Emit(type, writer, ref any);
        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }
}