using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class TypeRegistrationConstructionTests
{
    private readonly TypeResolutionFragments resolution = new();
    private readonly MistAssembly assembly;
    private readonly TypeBuilder builder;

    public TypeRegistrationConstructionTests()
    {
        _ = resolution.RegisterArray();
        assembly = Fragments.Built.Model.AddSelfAssembly("Test");
        builder = new TypeBuilder(Fragments.Builder);
    }

    private BindingFragments Fragments => resolution.Binding;

    [Fact]
    public void DeclarationsRegisterInWrittenOrderAndOnlyTheFilesOwnArePublished()
    {
        var (file, result) = Build("""
            namespace A { class First { class Nested { } } namespace B { enum Second { } } }
            type Third<T, U> = new Int32;
            abstract Fourth { }
            namespace A { type Fifth<T> = Int32; struct Sixth { } }
            """);

        Assert.Equal(
            ["A.First", "A.B.Second", "Probe.Third<,>", "Probe.Fourth", "A.Fifth<>", "A.Sixth"],
            result.Types.Select(type => type.FullyQualifiedName));
        Assert.Equal(
            [typeof(ClassType), typeof(EnumType), typeof(Newtype), typeof(AbstractType), typeof(TypeAlias), typeof(StructType)],
            result.Types.Select(type => type.GetType()));
        Assert.All(result.Types, type => Assert.Same(assembly, type.Assembly));
        Assert.Equal(["Third<,>", "Fourth"], result.Types.Where(type => Published(file, type.Name) == type).Select(type => type.Name));
        Assert.Null(Published(file, "Nested"));
        Assert.Equal("Probe", Assert.IsType<NamespaceScope>(result.Types[2].Scope.Parent).NamespaceName);
        Assert.Same(file, result.Types[0].Scope.Parent!.Parent);
        Assert.Same(result.Types[0].Scope.Parent, result.Types[1].Scope.Parent!.Parent);
        Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ExtensionsAndConformancesWaitInTheScopeAndNamespaceTheyWereWrittenIn()
    {
        var (file, result) = Build("""
            extension(Int32 a) { }
            with Widget : IShown { Draw as Show; }
            class Widget { }
            namespace Outer { extension(Int32 b) { } namespace Inner { extension(Int32 c) { } } }
            """);

        var pending = Fragments.Builder.PendingExtensions;
        Assert.Equal([("a", "Probe"), ("b", "Outer"), ("c", "Outer.Inner")], pending.Select(entry => (entry.Ast.ReceiverName.Lexeme, entry.NamespaceName)));
        var conformance = Assert.Single(Fragments.Builder.PendingConformances);
        var level = Assert.Single(result.Types).Scope.Parent;
        Assert.Equal("Probe", conformance.NamespaceName);
        Assert.Same(level, conformance.Scope);
        Assert.Same(level, pending[0].DeclaringScope);
        Assert.Same(file, pending[1].DeclaringScope.Parent);
        Assert.Same(pending[1].DeclaringScope, pending[2].DeclaringScope.Parent);
        Assert.Superset(new HashSet<string> { "Probe", "Outer", "Outer.Inner" }, Fragments.Built.Model.Namespaces.Keys.ToHashSet());
    }

    [Fact]
    public void AFileScopedBodyPublishesItsTypesButNotThoseOfItsBlocks()
    {
        var (file, result) = Build("namespace Probe; class Own { } extension(Int32 a) { } namespace Deep { class Far { } }");

        Assert.Equal(["Probe.Own", "Probe.Deep.Far"], result.Types.Select(type => type.FullyQualifiedName));
        Assert.Same(result.Types[0], Published(file, "Own"));
        Assert.Null(Published(file, "Far"));
        Assert.Same(result.Types[0].Scope.Parent, Assert.Single(Fragments.Builder.PendingExtensions).DeclaringScope);
        Assert.Same(result.Types[0].Scope.Parent, result.Types[1].Scope.Parent!.Parent);
    }

    [Fact]
    public void EveryNestedKindIsAttachedToItsOwnerAndLeftOutOfTheResult()
    {
        var (_, result) = Build("""
            class Holder<T> {
                class A<U> { struct Deep { } } struct B { } abstract C { } enum D { } type E<K, V> = new Int32; type F<X> = Int32;
            }
            """);

        var holder = Assert.Single(result.Types);
        Assert.Equal(["A<>", "B", "C", "D", "E<,>", "F<>"], holder.NestedTypes.Select(type => type.Name));
        Assert.Equal(
            [typeof(ClassType), typeof(StructType), typeof(AbstractType), typeof(EnumType), typeof(Newtype), typeof(TypeAlias)],
            holder.NestedTypes.Select(type => type.GetType()));
        Assert.All(holder.NestedTypes, type =>
        {
            Assert.Same(holder, type.DeclaringType);
            Assert.Same(holder.Scope, type.Scope.Parent);
            Assert.Same(assembly, type.Assembly);
            Assert.Same(type, Fragments.Built.Model.TypesByFQN[$"Probe.Holder<>.{type.Name}"]);
        });
        Assert.Equal("Probe.Holder<>.A<>.Deep", Assert.Single(holder.NestedTypes[0].NestedTypes).FullyQualifiedName);
        Assert.Equal(["K", "V"], Assert.IsType<Newtype>(holder.NestedTypes[4]).TypeParametersList.Select(parameter => parameter.Name));
    }

    [Theory]
    [InlineData("class N { }", "N: int", false)]
    [InlineData("class P { }", "params P", true)]
    public void ANestedNameConflictsOnlyWithAParameterThatNamesATypeOrPack(string nested, string parameter, bool refused)
    {
        var (_, result) = Build($"class Holder<{parameter}> {{ {nested} }}");

        Assert.Equal(refused ? ["MIST0700"] : [], Numbers());
        _ = Assert.Single(Assert.Single(result.Types).NestedTypes);
    }

    [Fact]
    public void ARepeatedTypeIsRefusedAtItselfAndStillTakesTheFilesName()
    {
        var (file, result) = Build("class Twin { }\nclass Twin { enum Inner { } enum Inner { } }");

        var refusals = Fragments.Diagnostics.ToImmutableArray();
        Assert.Equal([("MIST0295", 2, 1), ("MIST0295", 2, 29)], refusals.Select(At));
        Assert.Equal(2, result.Types.Length);
        Assert.Same(result.Types[0], Fragments.Built.Model.TypesByFQN["Probe.Twin"]);
        Assert.Same(result.Types[1], Published(file, "Twin"));
        Assert.Equal(2, result.Types[1].NestedTypes.Count);
    }

    [Theory]
    [InlineData("", "Owned,Borrowed,Frozen,ReadonlyRef,Unrestricted", "Borrowed,Frozen,ReadonlyRef,Unrestricted")]
    [InlineData("where T : class", "Owned,Borrowed,Frozen,ReadonlyRef,Unrestricted", "Borrowed,Frozen,ReadonlyRef,Unrestricted")]
    [InlineData("where T : class, relevant", "", "Borrowed,Frozen,ReadonlyRef,Unrestricted")]
    [InlineData("where T : class where T : linear", "", "Borrowed,Frozen,ReadonlyRef")]
    [InlineData("where T : affine", "", "Borrowed,Frozen,ReadonlyRef")]
    [InlineData("where T : owned", "", "Borrowed,Frozen,ReadonlyRef")]
    [InlineData("where U : linear", "Owned,Borrowed,Frozen,ReadonlyRef,Unrestricted", "Borrowed,Frozen,ReadonlyRef,Unrestricted")]
    public void TheSlotsBoundsChooseTheVariantsAndTheirOrder(string bounds, string undisciplined, string storage)
    {
        var (file, result) = Build($"@discipline class Box<@discipline T, U> {bounds} {{ class Cell {{ }} }}");

        var source = Assert.IsType<ClassType>(result.Types[0]);
        var variants = result.Types.Skip(1).Cast<ClassType>().ToArray();
        Assert.Equal(
            Modes(undisciplined).Select(mode => $"Box\u02B9Owned\u02B9{mode}<,>").Concat(Modes(storage).Select(mode => $"Box\u02B9{mode}<,>")),
            variants.Select(variant => variant.Name));
        Assert.Equal(variants, source.UndisciplinedProjections.Values.Concat(source.StorageProjections.Values));
        Assert.Same(source, Published(file, "Box<,>"));
        Assert.All(variants, variant =>
        {
            Assert.Same(source, variant.ProjectionSource);
            Assert.Same(source.DeclarationNode, variant.DeclarationNode);
            Assert.Same(source.Scope.Parent, variant.Scope.Parent);
            Assert.Same(variant, (variant.IsUndisciplinedProjection ? source.UndisciplinedProjections : source.StorageProjections)[variant.ProjectionMode]);
            Assert.Equal([variant.ProjectionMode, null], variant.TypeParametersList.Select(parameter => parameter.ProjectedOwnership));
            Assert.NotSame(source.TypeParametersList[0], variant.TypeParametersList[0]);
            Assert.Same(variant, variant.TypeParametersList[0].DeclaringType);
            var cell = Assert.Single(variant.NestedTypes);
            Assert.Same(variant, cell.DeclaringType);
            Assert.NotSame(source.NestedTypes[0], cell);
            Assert.Null(Published(file, variant.Name));
        });
        Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("@discipline class Box<T> { }", "MIST0685", 1)]
    [InlineData("@discipline class Box<@discipline T, @discipline U> { }", "MIST0685", 1)]
    [InlineData("class Box { @discipline class Inner<@discipline T> { } }", "MIST0685", 1)]
    public void AnIneligibleProjectionIsRefusedOnceAndKeepsItsOrdinaryType(string text, string number, int types)
    {
        var (_, result) = Build(text);

        Assert.Equal([number], Numbers());
        Assert.Equal(types, result.Types.Length);
    }

    [Fact]
    public void AnIneligibleNestedProjectionIsRefusedInEveryVariantOfItsHolder()
    {
        var (_, result) = Build("@discipline class Box<@discipline T> where T : linear { @discipline class Inner { } }");

        Assert.Equal(4, result.Types.Length);
        Assert.Equal(Enumerable.Repeat("MIST0685", 4), Numbers());
    }

    [Fact]
    public void EachFilesStatementsBecomeTheirOwnNumberedProgram()
    {
        var (file, first) = Build("Int32 a = 1; class Between { } Int32 b = 2;");
        var (_, none) = Build("class Alone { }");
        var (_, second) = Build("Int32 c = 3;");

        Assert.Equal(["Between"], first.Types.Select(type => type.Name));
        Assert.Null(none.TopLevelMethod);
        Assert.Equal(["Alone"], none.Types.Select(type => type.Name));
        Assert.Empty(second.Types);
        var main = Assert.IsType<Method>(first.TopLevelMethod);
        var program = Assert.IsType<ClassType>(Fragments.Built.Model.TypesByFQN["Probe.$TopLevel"]);
        Assert.Same(main, Assert.Single(program.MethodsList));
        Assert.Same(second.TopLevelMethod, Assert.Single(Assert.IsType<ClassType>(Fragments.Built.Model.TypesByFQN["Probe.$TopLevel1"]).MethodsList));
        Assert.Same(first.Types[0].Scope.Parent, program.Scope.Parent);
        Assert.Same(program.Scope, main.Scope);
        Assert.Same(assembly, program.Assembly);
        Assert.Null(program.DeclarationNode);
        Assert.Null(Published(file, "$TopLevel"));
        Assert.Empty(assembly.EntryPoints);
        Assert.Equal(("Main", true, Fragments.Built.Type("Void")), (main.Name, main.IsTopLevelProgram, main.ReturnType));
        Assert.Equal((Accessibility.Public, true), (main.Modifiers.Accessibility, main.Modifiers.IsStatic));
        Assert.Equal((Accessibility.Public, true), (program.Modifiers.Accessibility, program.Modifiers.IsStatic));
        var args = Assert.Single(main.ParametersList);
        Assert.Equal("args", args.Name);
        Assert.Same(resolution.Resolver.ConstructArray(Fragments.Built.Type("String"), null), args.Type);
        Assert.Equal(2, main.Body!.Node.Statements.Length);
        Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
    }

    private (FileScope File, TypeBuilderResult Result) Build(string text)
    {
        var file = new FileScope(Fragments.Types, Fragments.Built.Model, Fragments.Diagnostics);
        var unit = ParsedSyntax.Parse(new SourceText("", text), MistParser.WithPositions.ParseCompilationUnit);
        return (file, builder.Build(file, "Probe", unit, assembly));
    }

    private static object? Published(FileScope file, string name)
    {
        return (file.Lookup(new LookupRequest(name, MemberVisibility.None, null)) as TypeResult)?.Type;
    }

    private IEnumerable<string> Numbers()
    {
        return Fragments.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value);
    }

    private static (string Number, int Line, int Column) At(Diagnostic finding)
    {
        var start = finding.Position().Start;
        return (finding.Number.Value, start.Line, start.Column);
    }

    private static IEnumerable<OwnershipKind> Modes(string names)
    {
        return names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<OwnershipKind>);
    }
}