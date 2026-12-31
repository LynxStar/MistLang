using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NamespaceConstructionTests
{
    [Theory]
    [InlineData("A", "B", "A.B")]
    [InlineData("A.B", "C.D", "A.B.C.D")]
    [InlineData("A", "A.B", "A.A.B")]
    public void NestedDeclarationsComposeTheirFullNames(string outer, string inner, string expected)
    {
        var f = new Construction();
        var types = f.Build($"namespace {outer} {{ namespace {inner} {{ class Value {{ }} }} }}").Types;
        var type = Assert.Single(types);

        Assert.Equal(expected, type.NamespaceName);
        Assert.Equal($"{expected}.Value", type.FullyQualifiedName);
        Assert.Equal(new[] { outer, expected }.Order(), f.Model.Namespaces.Keys.Order());
        Assert.Same(type, Assert.IsType<TypeResult>(f.File.Lookup(Request(type.FullyQualifiedName))).Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IntrinsicIdentityIsAvailableBeforeAmbientRegistration(bool intrinsic)
    {
        var f = new Construction();
        var modifier = intrinsic ? "intrinsic " : "";
        var type = Assert.IsType<ClassType>(Assert.Single(f.Build($"namespace Standard {{ {modifier}class Collection {{ }} }}").Types));

        Assert.Equal(intrinsic, type.IsIntrinsic);
    }

    [Fact]
    public void EachProjectionDeclaresItsOwnEnumeratorInItsOwnScope()
    {
        var f = new Construction();
        var types = f.Build("""
            namespace Demo {
                @discipline class Container<@discipline T> {
                    struct Enumerator { }
                }
            }
            """).Types;
        var source = Assert.Single(types.OfType<ClassType>(), type => type.ProjectionSource is null);
        Assert.NotEmpty(source.StorageProjections);
        Assert.NotEmpty(source.UndisciplinedProjections);
        foreach(var container in source.StorageProjections.Values.Concat(source.UndisciplinedProjections.Values).Append(source))
        {
            var nested = Assert.IsType<StructType>(Assert.Single(container.NestedTypes));
            Assert.Same(container, nested.DeclaringType);
            Assert.Same(container.Scope, nested.Scope.Parent);
            Assert.Same(nested, f.Model.FindQualifiedType(nested.FullyQualifiedName));
        }
    }

    [Fact]
    public void EmptyNestedBlocksAreRegisteredBeforeTypesAreBuilt()
    {
        var f = new Construction();
        _ = f.Register("namespace A { namespace B.C { namespace D { } } }");

        Assert.Equal(new[] { "A", "A.B.C", "A.B.C.D" }, f.Model.Namespaces.Keys.Order());
        Assert.Equal("A.B.C", Assert.IsType<NamespaceResult>(f.Model.LookupQualified("A", "B.C")).NamespaceName);
        Assert.Empty(f.Model.TypesByFQN);
    }

    [Fact]
    public void EightLevelsPreserveEveryPrefix()
    {
        var f = new Construction();
        var openings = string.Concat(Enumerable.Range(1, 8).Select(level => $"namespace N{level} {{ "));
        var type = Assert.Single(f.Build(openings + "class Value { }" + new string('}', 8)).Types);
        var expected = Enumerable.Range(1, 8).Select(level => string.Join('.', Enumerable.Range(1, level).Select(i => $"N{i}"))).ToArray();

        Assert.Equal(expected, f.Model.Namespaces.Keys.Order());
        Assert.Equal(expected[^1], type.NamespaceName);
        Assert.Same(type, Assert.IsType<TypeResult>(f.Model.LookupQualified(expected[^1], "Value")).Type);
    }

    [Fact]
    public void RepeatedNestedAndQualifiedBlocksShareLookupAcrossFiles()
    {
        var f = new Construction();
        var first = Assert.Single(f.Build("namespace A { namespace B { class First { } } }").Types);
        var sharedNamespace = f.Model.Namespaces["A.B"];
        var second = Assert.Single(f.Build("namespace A { namespace B { class Second { } } }").Types);
        var third = Assert.Single(f.Build("namespace A.B { class Third { } }").Types);

        Assert.Same(sharedNamespace, f.Model.Namespaces["A.B"]);
        Assert.Same(second, Assert.IsType<TypeResult>(first.Scope.Lookup(Request("Second"))).Type);
        Assert.Same(first, Assert.IsType<TypeResult>(second.Scope.Lookup(Request("First"))).Type);
        Assert.Same(third, Assert.IsType<TypeResult>(first.Scope.Lookup(Request("Third"))).Type);
        Assert.Equal(3, f.Model.TypesByFQN.Count);
    }

    [Fact]
    public void SiblingNamespacesKeepSameNamedTypesDistinct()
    {
        var f = new Construction();
        var types = f.Build("""
            namespace A {
                namespace Left { class Value { } class LeftOnly { } }
                namespace Right { class Value { } }
            }
            """).Types;
        var left = Assert.Single(types, type => type.FullyQualifiedName == "A.Left.Value");
        var right = Assert.Single(types, type => type.FullyQualifiedName == "A.Right.Value");

        Assert.Same(left, Assert.IsType<TypeResult>(left.Scope.Lookup(Request("Value"))).Type);
        Assert.Same(right, Assert.IsType<TypeResult>(right.Scope.Lookup(Request("Value"))).Type);
        _ = Assert.IsType<NotFoundResult>(right.Scope.Lookup(Request("LeftOnly")));
        _ = Assert.IsType<NotFoundResult>(f.File.Lookup(Request("Value")));
    }

    [Fact]
    public void NestedScopesSeeAncestorsAndShadowTheirTypes()
    {
        var f = new Construction();
        var types = f.Build("""
            namespace A {
                class Ancestor { }
                class Shared { }
                namespace B {
                    class Shared { }
                    namespace C { class Leaf { } }
                }
            }
            """).Types;
        var ancestor = Assert.Single(types, type => type.Name == "Ancestor");
        var nearest = Assert.Single(types, type => type.FullyQualifiedName == "A.B.Shared");
        var leaf = Assert.Single(types, type => type.Name == "Leaf");

        Assert.Same(ancestor, Assert.IsType<TypeResult>(leaf.Scope.Lookup(Request("Ancestor"))).Type);
        Assert.Same(nearest, Assert.IsType<TypeResult>(leaf.Scope.Lookup(Request("Shared"))).Type);
        Assert.Equal("A.B.C", Assert.IsType<NamespaceResult>(nearest.Scope.Lookup(Request("C"))).NamespaceName);
    }

    [Fact]
    public void ImportsExposeNestedTypesFromAnotherFile()
    {
        var f = new Construction();
        var value = Assert.Single(f.Build("namespace A { namespace B.C { class Value { } } }").Types);
        _ = f.Build("using A.B.C;");

        Assert.Same(value, Assert.IsType<TypeResult>(f.File.Lookup(Request("Value"))).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void TopLevelBlocksRemainIndependentOfTheInferredNamespace()
    {
        var f = new Construction();
        var types = f.Build("""
            namespace A.B { class First { } }
            namespace A.B { class Second { } }
            namespace Other { class Third { } }
            """).Types;

        Assert.Equal(new[] { "A.B.First", "A.B.Second", "Other.Third" }, types.Select(type => type.FullyQualifiedName));
        Assert.Equal(new[] { "A.B", "Other" }, f.Model.Namespaces.Keys.Order());
        Assert.Same(types[1], Assert.IsType<TypeResult>(types[0].Scope.Lookup(Request("Second"))).Type);
        _ = Assert.IsType<NotFoundResult>(types[0].Scope.Lookup(Request("Third")));
    }

    [Theory]
    [InlineData("alias")]
    [InlineData("with")]
    [InlineData("alias and class")]
    public void AFileWhoseDeclarationsEraseStillDeclaresItsNamespaceForAnEarlierFilesUsing(string declarations)
    {
        var f = new Construction();
        _ = f.Build("using Inferred;");
        _ = f.Build(new CompilationUnitNode { Items = [.. TopLevel(declarations)] });

        Assert.Empty(f.Validate());
        Assert.Equal(["Inferred"], f.Model.Namespaces.Keys);
    }

    [Fact]
    public void AUsingOfANamespaceNoFileDeclaresIsStillRefused()
    {
        var f = new Construction();
        _ = f.Build("using Inferred.Missing;");
        _ = f.Build(new CompilationUnitNode { Items = [.. TopLevel("alias"), .. TopLevel("with")] });

        Assert.Equal("MIST0293", Assert.Single(f.Validate()).Number.Value);
    }

    [Fact]
    public void ABlockInAFileScopedNamespaceIsRegisteredWhereItsTypesAreEvenWhenEmpty()
    {
        var f = new Construction();
        var types = f.Build("""
            namespace Outer;
            namespace Empty { }
            namespace Full { class Value { } }
            """).Types;

        Assert.Equal("Outer.Full.Value", Assert.Single(types).FullyQualifiedName);
        Assert.Equal(new[] { "Outer.Empty", "Outer.Full" }, f.Model.Namespaces.Keys.Order());
    }

    [Theory]
    [InlineData("A.B.C")]
    [InlineData("A . B . C")]
    public void AFileScopedNamespaceRegistersEveryNameSegment(string writtenName)
    {
        var f = new Construction();
        var type = Assert.Single(f.Build($"namespace {writtenName};\nclass Value {{ }}").Types);

        Assert.Equal("A.B.C", type.NamespaceName);
        Assert.Equal("A.B.C.Value", type.FullyQualifiedName);
        Assert.Equal(["A.B.C"], f.Model.Namespaces.Keys);
        Assert.Same(type, f.Model.TypesByFQN["A.B.C.Value"]);
    }

    private static IEnumerable<TopLevelItemNode> TopLevel(string declarations)
    {
        if(declarations.Contains("alias", StringComparison.Ordinal))
        {
            yield return new TypeItemTopLevelItemNode
            {
                TypeDeclaration = new TypeAliasTypeTypeDeclarationNode
                {
                    TypeAliasDeclaration = new TypeAliasDeclarationNode { Name = MistTypeGenerator.MakeToken("Count") },
                },
            };
        }

        if(declarations.Contains("with", StringComparison.Ordinal))
        {
            yield return new WithItemTopLevelItemNode
            {
                WithDeclaration = new WithDeclarationNode
                {
                    TypeName = MistTypeGenerator.MakeToken("Logger"),
                    AbstractName = MistTypeGenerator.MakeToken("INamed"),
                },
            };
        }

        if(declarations.Contains("class", StringComparison.Ordinal))
        {
            yield return ParsedSyntax.Parse("class Box { }", MistParser.WithPositions.ParseTopLevelItem);
        }
    }

    private static LookupRequest Request(string name)
    {
        return new LookupRequest(name, MemberVisibility.None, null);
    }

    private sealed class Construction
    {
        public Model Model { get; } = new();
        public DiagnosticBag Diagnostics { get; } = new();
        public FileScope File { get; private set; } = null!;
        private readonly BuilderContext context;
        private readonly NamespaceBuilder namespaces;
        private readonly TypeBuilder types;

        public Construction()
        {
            context = new BuilderContext(Model, Diagnostics, NullAmbientTypeProvider.Instance);
            _ = Model.AddSelfAssembly("Test");
            namespaces = new NamespaceBuilder(context);
            types = new TypeBuilder(context);
        }

        public TypeBuilderResult Build(string text)
        {
            var source = new SourceText("", text);
            return Build(ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit), source);
        }

        public TypeBuilderResult Build(CompilationUnitNode ast, SourceText? source = null)
        {
            var fileNamespace = Register(ast, source);
            var result = types.Build(File, fileNamespace, ast, Model.SelfAssembly!);
            Assert.Empty(Diagnostics.ToImmutableArray());
            return result;
        }

        public string Register(string text)
        {
            var source = new SourceText("", text);
            return Register(ParsedSyntax.Parse(source, MistParser.WithPositions.ParseCompilationUnit), source);
        }

        public ImmutableArray<Diagnostic> Validate()
        {
            UsingValidation.Run(context);
            return Diagnostics.ToImmutableArray();
        }

        private string Register(CompilationUnitNode ast, SourceText? source = null)
        {
            File = new FileScope(context.ScopeFor(Model.SelfAssembly!), Model, Diagnostics);
            return Assert.IsType<string>(namespaces.Build(File, ast, source ?? new SourceText("", ""), "Inferred", "/project"));
        }
    }
}