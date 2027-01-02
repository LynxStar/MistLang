using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

public sealed class ImportScopeLookupTests
{
    private static readonly MistAssembly Source = new Model().AddSelfAssembly("Probe");

    [Fact]
    [Trait("Tier", "1")]
    public void TheSelectedBuildSuppliesEveryDecision()
    {
        var target = typeof(ImportScopeLookupTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ImportingScope).Assembly;

        Assert.All(
            [typeof(ImportList), typeof(TopLevelTypes), typeof(NamespaceLookup), typeof(ImportAnswer), typeof(ImportConflict), typeof(IImportLevel), typeof(INamespaceLookup)],
            type =>
            {
                Assert.Equal(target, type.Assembly.GetName().Name);
                Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
            });
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ImportsKeepFirstInsertionOrderAndReadThroughOneLiveView()
    {
        var imports = new ImportList();
        var view = imports.Names;

        foreach(var name in new[] { "B", "A", "b", "B", "C" })
        {
            imports.Declare(name);
        }

        Assert.Equal(["B", "A", "b", "C"], view);

        imports.Withdraw("B");
        imports.Withdraw("Absent");
        Assert.Equal(["A", "b", "C"], view);

        imports.Declare("B");
        Assert.Equal(["A", "b", "C", "B"], view);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASourceAnswerNeverStartsTheProjectedPass()
    {
        var level = new Level();
        _ = level.Projected("A");
        var declared = level.Declared("B");

        var answer = Import("A", "B", "C").Lookup("Name", level);

        Assert.Same(declared, Assert.IsType<TypeResult>(answer.Result).Type);
        Assert.Null(answer.Conflict);
        Assert.Equal(["A", "B", "C"], level.Probes);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyASourceMissStartsTheProjectedPass(bool hasProjected)
    {
        var level = new Level();
        var projected = hasProjected ? level.Projected("B") : null;

        var answer = Import("A", "B").Lookup("Name", level);

        Assert.Same(projected, (answer.Result as TypeResult)?.Type);
        Assert.Equal(hasProjected, answer.Result is not NotFoundResult);
        Assert.Null(answer.Conflict);
        Assert.Equal(["A", "B", "A", "B"], level.Probes);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, 4)]
    [InlineData(false, 8)]
    public void AConflictNamesTheFirstMatchAndTheLastThatDiffers(bool fromSource, int probes)
    {
        var level = new Level();
        var held = fromSource ? level.Declared("A") : level.Projected("A");
        _ = fromSource ? level.Declared("B") : level.Projected("B");
        _ = fromSource ? level.Declared("C") : level.Projected("C");
        level.Types["D"] = held;

        var answer = Import("A", "B", "C", "D").Lookup("Name", level);

        Assert.Same(level.ErrorType, Assert.IsType<TypeResult>(answer.Result).Type);
        Assert.Equal(("A", "C"), (answer.Conflict?.First, answer.Conflict?.Last));
        Assert.Equal(probes, level.Probes.Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OneTypeReachedThroughTwoImportsIsNoConflict()
    {
        var level = new Level();
        var shared = level.Declared("A");
        level.Types["B"] = shared;

        var answer = Import("A", "B").Lookup("Name", level);

        Assert.Same(shared, Assert.IsType<TypeResult>(answer.Result).Type);
        Assert.Null(answer.Conflict);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOwnTypeAnswersBeforeAnyImportIsProbed()
    {
        var level = new Level();
        var imported = level.Declared("A");
        var own = Type(Source);
        var types = new TopLevelTypes();
        types.Declare("Name", own);

        Assert.Same(own, Assert.IsType<TypeResult>(types.Lookup("Name", Import("A"), level).Result).Type);
        Assert.Empty(level.Probes);
        Assert.Same(imported, Assert.IsType<TypeResult>(types.Lookup("Other", Import("A"), level).Result).Type);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOwnTypeIsReplacedOnlyByReference()
    {
        var level = new Level();
        var (held, twin, replacement) = (Type(Source), Type(Source), Type(Source));
        var types = new TopLevelTypes();
        types.Replace(held, replacement);
        _ = Assert.IsType<NotFoundResult>(types.Lookup("Name", Import(), level).Result);

        types.Declare("Name", held);
        types.Replace(twin, replacement);
        Assert.Same(held, Assert.IsType<TypeResult>(types.Lookup("Name", Import(), level).Result).Type);

        types.Replace(held, replacement);
        Assert.Same(replacement, Assert.IsType<TypeResult>(types.Lookup("Name", Import(), level).Result).Type);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Outer", true, true, "type", "type Outer|Name")]
    [InlineData("Outer", false, true, "Outer.Name", "type Outer|Name,namespace Outer.Name")]
    [InlineData("", false, true, "Name", "type |Name,namespace Name")]
    [InlineData("Outer", false, false, null, "type Outer|Name,namespace Outer.Name")]
    public void ANamespaceAnswersItsTypeThenItsNestedNamespace(string name, bool hasType, bool hasNested, string? expected, string probes)
    {
        var level = new Nesting(hasType ? Type(Source) : null, hasNested);

        var found = NamespaceLookup.Resolve(name, "Name", level);

        Assert.Equal(expected, found switch
        {
            TypeResult type when ReferenceEquals(type.Type, level.Held) => "type",
            NamespaceResult nested => nested.NamespaceName,
            _ => null,
        });
        Assert.Equal(expected is null, found is NotFoundResult);
        Assert.Equal(probes, string.Join(",", level.Probes));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AConflictIsReportedOnceToTheRequestsOwnBagWhenItHasOne(bool overrides)
    {
        var (shared, own) = (new DiagnosticBag(), new DiagnosticBag());
        var model = ModelWith("A", "B");
        var file = new FileScope(new Scope(null), model, shared);
        file.DeclareImport("A");
        file.DeclareImport("B");
        var node = HandBuiltModel.Node(offset: 7, path: "imports.mist");

        var found = file.Lookup(new LookupRequest("Name", MemberVisibility.None, node, overrides ? own : null));

        Assert.Same(ErrorType.Instance, Assert.IsType<TypeResult>(found).Type);
        var diagnostic = Assert.Single((overrides ? own : shared).ToImmutableArray());
        Assert.Equal(("MIST0299", DiagnosticHelper.ResolveLocation(node).Location), (diagnostic.Number.Value, diagnostic.Location));
        Assert.Empty((overrides ? shared : own).ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAssemblysImportsAreAskedOnlyWhenTheFileMisses(bool fileAnswers)
    {
        var diagnostics = new DiagnosticBag();
        var model = ModelWith("A", "B", "C");
        var assembly = model.SelfAssembly!;
        assembly.GlobalUsings = ["A", "B", "A"];
        var project = new AssemblyScope(new ProgramScope(model), assembly, model, diagnostics);
        var file = new FileScope(project, model, diagnostics);
        file.DeclareImport(fileAnswers ? "C" : "Absent");

        var found = file.Lookup(new LookupRequest("Name", MemberVisibility.None, HandBuiltModel.Node()));

        Assert.Equal(["A", "B"], project.Imports);
        Assert.Same(fileAnswers ? model.FindType("C", "Name") : ErrorType.Instance, Assert.IsType<TypeResult>(found).Type);
        Assert.Equal(fileAnswers ? 0 : 1, diagnostics.ToImmutableArray().Length);
    }

    private static Model ModelWith(params string[] namespaces)
    {
        var model = new Model();
        var assembly = model.AddSelfAssembly("Probe");
        foreach(var name in namespaces)
        {
            Assert.True(model.RegisterType(Type(assembly, name)));
        }

        return model;
    }

    private static ImportList Import(params string[] names)
    {
        var imports = new ImportList();
        foreach(var name in names)
        {
            imports.Declare(name);
        }

        return imports;
    }

    private static ClassType Type(MistAssembly assembly, string namespaceName = "Probe")
    {
        return new ClassType("Name", namespaceName, new Scope(null), null, null) { Assembly = assembly };
    }

    private sealed class Level : IImportLevel
    {
        public Dictionary<string, IMistType> Types { get; } = [];

        public List<string> Probes { get; } = [];

        public IMistType ErrorType { get; } = Type(Source);

        public IMistType Declared(string namespaceName)
        {
            return Types[namespaceName] = Type(Source);
        }

        public IMistType Projected(string namespaceName)
        {
            return Types[namespaceName] = Type(MistAssembly.Ambient);
        }

        public IMistType? FindType(string namespaceName, string name)
        {
            Probes.Add(namespaceName);
            return Types.GetValueOrDefault(namespaceName);
        }
    }

    private sealed class Nesting(IMistType? held, bool hasNested) : INamespaceLookup
    {
        public IMistType? Held => held;

        public List<string> Probes { get; } = [];

        public IMistType? FindType(string namespaceName, string name)
        {
            Probes.Add($"type {namespaceName}|{name}");
            return held;
        }

        public bool IsKnownNamespace(string name)
        {
            Probes.Add($"namespace {name}");
            return hasNested;
        }

        public LookupResult NamespaceNamed(string name)
        {
            return new NamespaceResult(name);
        }
    }
}