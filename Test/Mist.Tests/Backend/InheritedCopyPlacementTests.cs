using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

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
        copy = built.Interner.GetOrCreateConstructedType(holder, [part]);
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
    [InlineData("two classes that enter the hierarchy at different .NET classes")]
    [InlineData("a generic class that enters the hierarchy")]
    public void ACopyNoSingleClassCanHoldTakesTheProtectedTypeFromEachClassThatNamesIt(string holding)
    {
        var entry = Deriving("Entry", native);
        Hold(entry, "Held", copy);
        if(holding.StartsWith("two", StringComparison.Ordinal))
        {
            var further = Declare("Further", native.Assembly);
            further.BaseType = native;
            Hold(Deriving("Second", further), "Held", copy);
        }
        else
        {
            _ = Parameter(entry, entry.Scope, "U");
        }

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var users = unit.Types.Where(type => !ReferenceEquals(type, holder)).Cast<ClassType>().Select(type => Emit(type, diagnostics)).ToList();

        Assert.Null(UnionSpecialization.DependencyPlacement(copy));
        Assert.Empty(UnionSpecialization.InheritedInto(unit));
        Assert.Contains($"public class {UnionSpecialization.NameOf(copy)}<\u01C0Confined0> where \u01C0Confined0 : class\n", Emit(holder, diagnostics), StringComparison.Ordinal);
        Assert.All(users, user => Assert.Contains($"{UnionSpecialization.NameOf(copy)}<Probe.Native.Part> Held;", user, StringComparison.Ordinal));
    }

    [Fact]
    public void ACopyTwoClassesOfOneDotNetBaseUseIsDeclaredOnceInABaseGeneratedForBoth()
    {
        var (first, second) = (Deriving("First", native), Deriving("Second", native));
        Hold(first, "Held", copy);
        Hold(second, "Other", copy);
        var chained = new Constructor(native.Name, native, [new Parameter("size", built.Type("Int32")) { HasNativeDefault = true }], Public)
        {
            DeclaringType = native,
            NativeParameterDefaults = [4],
        };
        first.ConstructorsList.Add(new Constructor(first.Name, first, [], Public) { DeclaringType = first, ChainKind = ConstructorChainKind.Base, ChainedConstructor = chained });
        var diagnostics = new DiagnosticBag();

        using(UnionSpecialization.Enter(built.Model, diagnostics))
        {
            var shared = Assert.IsType<ClassType>(first.BaseType);
            Assert.Same(shared, second.BaseType);
            var name = UnionSpecialization.DependencyPlacement(copy)!.Name;
            var (inShared, inFirst, inSecond) = (Emit(shared, diagnostics), Emit(first, diagnostics), Emit(second, diagnostics));

            Assert.StartsWith($"public abstract class {shared.Name} : Probe.Native\n", inShared, StringComparison.Ordinal);
            Assert.Contains($"    protected {shared.Name}(int size = (int)(4)) : base(size)\n", inShared, StringComparison.Ordinal);
            Assert.Contains($"    protected {shared.Name}() : base()\n", inShared, StringComparison.Ordinal);
            Assert.Contains($"\n    protected class {name}\n", inShared, StringComparison.Ordinal);
            Assert.Contains($"{shared.Name}.{name} Held;", inFirst, StringComparison.Ordinal);
            Assert.Contains($"{shared.Name}.{name} Other;", inSecond, StringComparison.Ordinal);
            Assert.DoesNotContain($"class {name}", inFirst + inSecond, StringComparison.Ordinal);
        }

        Assert.All([first, second], type => Assert.Same(native, type.BaseType));
        Assert.Equal([holder, first, second], unit.Types);
    }

    [Fact]
    public void AnExtensionMethodCopiedForAProtectedDotNetTypeIsDeclaredBesideTheCopyItExtends()
    {
        var integer = built.Type("Int32");
        var thrice = ExtendHolder();
        var entry = Deriving("Entry", native);
        var plain = Declare("Plain", self);
        Call(entry, thrice, copy, part);
        Call(plain, thrice, built.Interner.GetOrCreateConstructedType(holder, [integer]), integer);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var (inEntry, inPlain, carrier) = (Emit(entry, diagnostics), Emit(plain, diagnostics), EmitCarrier(thrice, diagnostics));

        var (held, open) = (UnionSpecialization.Name(thrice, [part]), UnionSpecialization.Name(thrice, [integer]));
        Assert.Matches($@"private protected static class HolderExtensions\s+{{\s+internal static int {held}\([\w.]*{UnionSpecialization.DependencyPlacement(copy)!.Name} self\)", inEntry);
        Assert.Matches($@"return [\w.]*Entry\.HolderExtensions\.{held}\(", inEntry);
        Assert.Matches($@"return [\w.]*(?<!Entry\.)HolderExtensions\.{open}\(", inPlain);
        Assert.Contains($" {open}(this ", carrier, StringComparison.Ordinal);
        Assert.DoesNotContain(held, carrier, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExtensionMethodCopiedForClassesThatShareNoHolderTakesTheProtectedDotNetTypeFromEach()
    {
        var thrice = ExtendHolder();
        var further = Declare("Further", native.Assembly);
        further.BaseType = native;
        var (first, second) = (Deriving("First", native), Deriving("Second", further));
        Call(first, thrice, copy, part);
        Call(second, thrice, copy, part);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var (held, holding) = (UnionSpecialization.Name(thrice, [part]), UnionSpecialization.NameOf(copy));
        Assert.Matches($@"static int {held}<\u01C0Confined0>\(this [\w.]*{holding}<\u01C0Confined0> self\) where \u01C0Confined0 : class", EmitCarrier(thrice, diagnostics));
        Assert.All([first, second], user => Assert.Matches($@"return [\w.]*HolderExtensions\.{held}<Probe\.Native\.Part>\(", Emit(user, diagnostics)));
    }

    private Method ExtendHolder()
    {
        var integer = built.Type("Int32");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), At<ExtensionBlockDeclarationNode>()) { CarrierName = "HolderExtensions" };
        var closed = built.Interner.GetOrCreateConstructedType(holder, [Parameter(block, block.Scope, "U")]);
        block.ResolvedReceiverType = closed;
        block.Receiver = new LocalVariable("self", closed) { IsReceiver = true };
        var thrice = new Method("Thrice", integer, [], Public) { DeclaringBlock = block, Body = Returning(HandBuiltModel.Literal(integer, 3L)) };
        block.MethodsList.Add(thrice);
        unit.Extensions.Add(block);
        return thrice;
    }

    private void Call(ClassType user, Method extension, IMistType receiver, IMistType argument)
    {
        var called = ExtensionSpecialization.Close(extension, extension.DeclaringBlock!, [argument], built.Interner);
        built.Model.GenericCalls.Record(called, []);
        var held = new LocalVariable("held", receiver);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(held, null), new ReturnStatement(CloneFragments.Call(called, CloneFragments.Ref(held), 0), extension.ReturnType));
        _ = CloneFragments.Method(user, "Far", extension.ReturnType, body);
    }

    private static string EmitCarrier(Method extension, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        ExtensionBlockEmitter.Emit(extension.DeclaringBlock!, writer, diagnostics, ref anyEmitted);
        return writer.ToString();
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