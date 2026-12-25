using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Dropping a class value releases every droppable field of its runtime type exactly once whatever the static type of the
/// slot holding it, so the drops of a class hierarchy dispatch on the receiver. A struct is emitted flattened, so its
/// drop releases the fields its bases declare itself.
/// </summary>
public sealed class DropDispatchTests
{
    private readonly LifetimeFragments f = new();
    private readonly CompilationUnit unit = new() { SourcePath = "hand-built.mist" };

    public DropDispatchTests()
    {
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheDropsOfAHierarchyDispatchOnTheReceiver()
    {
        var parent = Linear("Parent", withField: true);
        var child = Linear("Child", withField: true, parent);

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Equal("virtual ", DropInsertion.DropModifier(parent));
            Assert.Equal("override ", DropInsertion.DropModifier(child));
            Assert.Matches(
                @"^public override void Drop\(\)\s*\{\s*try\s*\{\s*this\.Child_Held\.Drop\(\);\s*\}"
                    + @"\s*finally\s*\{\s*base\.Drop\(\);\s*\}\s*\}$",
                Synthesized(child));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ABaseWithNothingToReleaseDropsVirtuallyOnlyWhenASubclassHasSomething(bool extended, bool belowAFieldlessChild)
    {
        var parent = Linear("Parent", withField: false);
        var child = Linear("Child", withField: extended && !belowAFieldlessChild, parent);
        var grandchild = belowAFieldlessChild ? Linear("Grandchild", withField: true, child) : null;
        parent.DropsInSubclass = extended;

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Equal(extended, DropInsertion.SynthesizesDrop(parent));
            Assert.Equal(extended ? "Drop" : null, DropInsertion.ExitAction(parent));
            if(extended)
            {
                Assert.Matches(@"^public virtual void Drop\(\)\s*\{\s*\}$", Synthesized(parent));
            }

            if(grandchild is not null)
            {
                Assert.Equal("override ", DropInsertion.DropModifier(grandchild));
            }
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASealedClassWithNoSubclassKeepsAPlainDrop()
    {
        var alone = Linear("Alone", withField: true);
        alone.Modifiers = alone.Modifiers with { IsSealed = true };

        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.Equal("", DropInsertion.DropModifier(alone));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeclaredDropDispatchesLikeASynthesizedOne(bool declaredOnTheBase)
    {
        var parent = Linear("Parent", withField: true);
        var child = Linear("Child", withField: declaredOnTheBase, parent);
        var owner = declaredOnTheBase ? parent : child;
        var drop = new Method("Drop", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ExpressionStatement(f.Call(f.Peek, f.New(1)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.MethodsList.Add(drop);
        var writer = new CSharpWriter();

        using(CloneDemand.Enter(f.Model.Model))
        {
            BodyEmitter.ResetTemporaries();
            MethodEmitter.Emit(drop, emitReadonly: false, writer, new DiagnosticBag(), owner);
        }

        Assert.Matches(
            declaredOnTheBase
                ? @"^public virtual void Drop\(\)\s*\{(?![\s\S]*base\.Drop)[\s\S]*Sink\.Peek\([\s\S]*\}$"
                : @"public override void Drop\(\)\s*\{\s*try\s*\{[\s\S]*Sink\.Peek\([\s\S]*\}\s*finally\s*\{\s*base\.Drop\(\);\s*\}\s*\}",
            writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryDropOfAHierarchyWithAnAsyncOneReturnsATaskAndAwaitsItsBases(bool declaredOnTheBase)
    {
        var parent = Linear("Parent", withField: !declaredOnTheBase);
        var child = Linear("Child", withField: declaredOnTheBase, parent);
        var sibling = Linear("Sibling", withField: declaredOnTheBase, parent);
        var owner = declaredOnTheBase ? parent : child;
        var drop = Declared(owner);
        var other = declaredOnTheBase ? null : Declared(sibling);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(drop);

        using(AsyncPromotion.Enter(f.Model.Model))
        using(CloneDemand.Enter(f.Model.Model))
        {
            Assert.True(DropInsertion.AwaitsDrop(parent));
            Assert.True(DropInsertion.AwaitsDrop(child));
            if(declaredOnTheBase)
            {
                Assert.Matches(
                    @"^public override async \S*Task Drop\(\)\s*\{\s*try\s*\{\s*this\.Child_Held\.Drop\(\);\s*\}"
                        + @"\s*finally\s*\{\s*await base\.Drop\(\);\s*\}\s*\}$",
                    Synthesized(child));
                return;
            }

            Assert.Matches(@"^public virtual async \S*Task Drop\(\)\s*\{\s*this\.Parent_Held\.Drop\(\);\s*\}$", Synthesized(parent));
            Assert.True(AsyncPromotion.IsPromoted(other));
            var writer = new CSharpWriter();
            MethodEmitter.Emit(other!, emitReadonly: false, writer, new DiagnosticBag(), sibling);
            Assert.Matches(@"public override async \S*Task Drop\(\)[\s\S]*finally\s*\{\s*await base\.Drop\(\);", writer.ToString());
        }
    }

    [Theory]
    [Trait("Tier", "2")]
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "'Child'", "'Parent'")]
    [InlineData(true, "'Child<T>'", "'Parent'")]
    public void AnUnsharedDropIsReportedOnceAtTheSubclassWithItsDeclaredName(bool generic, string type, string named)
    {
        var parent = Linear("Parent", withField: true);
        parent.MethodsList.Add(new Method("Drop", f.Token, [], default) { DeclaringType = parent });
        var child = Linear("Child", withField: true, parent);
        if(generic)
        {
            child.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), child));
        }

        var diagnostics = new DiagnosticBag();

        using(CloneDemand.Enter(f.Model.Model))
        {
            TypeEmitter.EmitTypeBody(child, ConstraintClosureMap.Build(f.Model.Model, diagnostics), f.Model.Model.VariadicUses, new CSharpWriter(), diagnostics);
        }

        var refused = Assert.Single(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Number.Value == "MIST0572");
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Contains($"{type} has a Drop of its own while it derives from {named}", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructDropReleasesTheFieldsItsBasesDeclareItself()
    {
        var parent = HandBuiltModel.Struct("Parent");
        parent.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        parent.FieldsList.Add(new Field("Parent_Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = parent });
        var child = HandBuiltModel.Struct("Child");
        child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        child.BaseType = parent;
        child.FieldsList.Add(new Field("Child_Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = child });

        Assert.Matches(
            @"^public void Drop\(\)\s*\{\s*try\s*\{\s*this\.Parent_Held\.Drop\(\);\s*\}"
                + @"\s*finally\s*\{\s*this\.Child_Held\.Drop\(\);\s*\}\s*\}$",
            Synthesized(child));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructDropReleasesThePropertyStorageItsBasesDeclare()
    {
        var parent = HandBuiltModel.Struct("Parent");
        parent.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        parent.PropertiesList.Add(new Property("Held", f.Token, DeclarationFragments.Public)
        {
            DeclaringType = parent,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Public },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Public },
        });
        var child = HandBuiltModel.Struct("Child");
        child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        child.BaseType = parent;
        child.FieldsList.Add(new Field("Own", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = child });

        Assert.Matches(
            @"^public void Drop\(\)\s*\{\s*try\s*\{\s*this\.Held\.Drop\(\);\s*\}"
                + @"\s*finally\s*\{\s*this\.Own\.Drop\(\);\s*\}\s*\}$",
            Synthesized(child));
    }

    /// <summary>
    /// Only a declared drop is copied into a flattened struct.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void AStructBelowASynthesizedDropReleasesTheInheritedSlotsItself()
    {
        var parent = HandBuiltModel.Struct("Parent");
        parent.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        parent.FieldsList.Add(new Field("Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = parent });
        var linear = HandBuiltModel.Struct("Child");
        linear.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        linear.BaseType = parent;
        linear.FieldsList.Add(new Field("N", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = linear });
        var relevant = HandBuiltModel.Struct("Relevant");
        relevant.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        relevant.FieldsList.Add(new Field("Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = relevant });
        var plain = HandBuiltModel.Struct("Plain");
        plain.BaseType = relevant;

        Assert.True(DropInsertion.SynthesizesDrop(linear));
        Assert.Equal("Drop", DropInsertion.ExitAction(linear));
        Assert.Matches(@"^public void Drop\(\)\s*\{\s*this\.Held\.Drop\(\);\s*\}$", Synthesized(linear));
        Assert.True(DropInsertion.SynthesizesDrop(relevant));
        Assert.False(DropInsertion.SynthesizesDrop(plain));
        Assert.Null(DropInsertion.InheritedDrop(plain));
        Assert.Null(DropInsertion.ExitAction(plain));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructBelowADeclaredDropCallsTheCopyOfIt()
    {
        var parent = HandBuiltModel.Struct("Parent");
        parent.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        parent.FieldsList.Add(new Field("Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = parent });
        parent.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = parent });
        var child = HandBuiltModel.Struct("Child");
        child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        child.BaseType = parent;

        Assert.False(DropInsertion.SynthesizesDrop(child));
        Assert.Same(parent, DropInsertion.InheritedDrop(child));
        Assert.Equal("Drop", DropInsertion.ExitAction(child));
    }

    private Method Declared(ClassType owner)
    {
        var drop = new Method("Drop", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.MethodsList.Add(drop);
        return drop;
    }

    private ClassType Linear(string name, bool withField, ClassType? parent = null)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
        {
            Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
            BaseType = parent,
        };
        if(withField)
        {
            type.FieldsList.Add(new Field($"{name}_Held", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = type });
        }

        unit.Types.Add(type);
        return type;
    }

    private static string Synthesized(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var any = false;
        DropEmitter.Emit(type, writer, ref any);
        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }
}