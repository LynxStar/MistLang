using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedCopyPlacementTests
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly self;
    private readonly CompilationUnit unit = new() { SourcePath = "hand-built.mist" };
    private readonly ClassType native;
    private readonly ClassType part;
    private readonly ClassType holder;
    private readonly ConstructedType copy;

    public InheritedCopyPlacementTests()
    {
        self = built.Model.AddSelfAssembly("Probe");
        self.CompilationUnits.Add(unit);
        var framework = new MistAssembly("Framework", MistAssemblyKind.Ambient);
        native = Declare("Native", framework);
        part = Declare("Part", framework, native);
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        holder = Declare("Holder<>", self);
        var parameter = Parameter(holder, holder.Scope, "T");
        Hold(holder, "Value", built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]));
        copy = (ConstructedType)built.Interner.GetOrCreateConstructedType(holder, [part]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyClosedByAProtectedDotNetTypeIsDeclaredInTheOneClassThatEntersItsHierarchy(bool alsoInADerivedClass)
    {
        var entry = Deriving("Entry", native);
        Hold(entry, "Held", copy);
        var leaf = Deriving("Leaf", entry);
        if(alsoInADerivedClass)
        {
            Hold(leaf, "Other", copy);
        }

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var (inEntry, inLeaf, outside) = (Emit(entry, diagnostics), Emit(leaf, diagnostics), Emit(holder, diagnostics));

        var name = UnionSpecialization.DependencyPlacement(copy)!.Name;
        Assert.Contains($"\n    protected class {name}\n", inEntry, StringComparison.Ordinal);
        Assert.Contains($"{name} Held;", inEntry, StringComparison.Ordinal);
        Assert.DoesNotContain($"class {name}", inLeaf, StringComparison.Ordinal);
        Assert.Equal(alsoInADerivedClass, inLeaf.Contains($"{name} Other;", StringComparison.Ordinal));
        Assert.DoesNotContain("class", outside, StringComparison.Ordinal);
        Assert.Equal([holder], UnionSpecialization.InheritedInto(unit));
    }

    [Theory]
    [InlineData("two classes that enter the hierarchy")]
    [InlineData("a generic class that enters the hierarchy")]
    public void ACopyNoSingleClassCanHoldIsLeftInPlace(string holding)
    {
        var entry = Deriving("Entry", native);
        Hold(entry, "Held", copy);
        if(holding.StartsWith("two", StringComparison.Ordinal))
        {
            Hold(Deriving("Second", native), "Held", copy);
        }
        else
        {
            _ = Parameter(entry, entry.Scope, "U");
        }

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Null(UnionSpecialization.DependencyPlacement(copy));
        Assert.Empty(UnionSpecialization.InheritedInto(unit));
    }

    private ClassType Deriving(string name, ClassType parent)
    {
        var type = Declare(name, self);
        type.BaseType = parent;
        return type;
    }

    private ClassType Declare(string name, MistAssembly assembly, ClassType? declaring = null)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null) { Assembly = assembly, Modifiers = Public };
        declaring?.NestedTypes.Add(type);
        if(ReferenceEquals(assembly, self))
        {
            unit.Types.Add(type);
        }

        _ = built.Model.RegisterType(type);
        return type;
    }

    private static void Hold(ClassType owner, string name, IMistType type)
    {
        owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Protected }) { DeclaringType = owner });
    }

    private static string Emit(ClassType type, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }
}