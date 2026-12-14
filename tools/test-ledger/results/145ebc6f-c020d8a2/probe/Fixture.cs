using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

sealed class Fixture
{
    internal readonly Model Model = new();
    internal readonly List<(string Name, AnalysisScope Scope)> Scopes = [];
    internal readonly Dictionary<object, string> Labels = new(ReferenceEqualityComparer.Instance);

    internal static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private readonly string prefix;
    private int offset;
    internal readonly HashSet<string> Paths = new(StringComparer.Ordinal);
    internal readonly AnalysisScope Whole;

    internal Fixture(string prefix)
    {
        this.prefix = prefix;
        var assembly = Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "probe.mist" };
        assembly.CompilationUnits.Add(unit);
        Paths.Add(unit.SourcePath);
        var ordinary = Type("Plain", assembly);
        var owned = new StructType("Owned", "Probe", new Scope(null), null, TypeNode())
        { Assembly = assembly, Modifiers = Public with { IsOwned = true, Discipline = SubstructuralDiscipline.Linear } };
        Label(owned, "owned");
        var taskDefinition = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var ownedTask = new ConstructedType(taskDefinition, [owned]);
        Label(taskDefinition, "task-definition-shell");
        Label(ownedTask, "owned-task");
        var tuple = new TupleType([owned, ordinary]);
        Label(tuple, "tuple");
        var refined = Refined(ordinary, "anonymous", anonymous: true);
        var named = Refined(ordinary, "named", anonymous: false);
        var privateProperty = new Property("secret", ordinary, Public with { Accessibility = Accessibility.Private })
        { DeclaringType = ordinary, DeclarationNode = Node() };
        ordinary.PropertiesList.Add(privateProperty);
        var read = new PropertySubpattern(Node(), "secret", new RegexPattern(Node(), ordinary, "ok"), ordinary,
            new PropertyResult(privateProperty, ordinary, []));
        var propertyPredicate = new PropertyPattern(Node(), ordinary, [read]);
        refined.Predicate = new ConjunctionPattern(Node(), ordinary, [refined.Predicate!, propertyPredicate]);
        Label(privateProperty, "private-property");
        Label(propertyPredicate, "private-property-predicate");
        var unbound = new RefinedType(ordinary, Node());
        Label(unbound, "unbound-refinement");
        var source = Type("Source", assembly);
        var clone = new ClassType("Clone", "Probe", new Scope(null), null, source.DeclarationNode)
        {
            Assembly = assembly, Modifiers = Public, CloneSource = source, CloneSourceType = source,
            NewtypeDeclaration = new NewtypeDeclarationNode { Span = new(0, 1), Origin = Origin("clone.mist") },
        };
        Label(clone, "clone");
        Paths.Add("clone.mist");
        assembly.CompilationUnits.Add(new CompilationUnit { SourcePath = "clone.mist" });
        var projected = Type("Projected", assembly);
        projected.Modifiers = Public with { IsClrProjected = true };
        var alias = new TypeAlias("Alias", "Probe", new Scope(null), null, new TypeAliasDeclarationNode())
        { Assembly = assembly, Modifiers = Public, AliasedType = new UnionType([named, Refined(ordinary, "union-second", false), ordinary]) };
        Label(alias, "alias-union");
        var single = new TypeAlias("Single", "Probe", new Scope(null), null, new TypeAliasDeclarationNode())
        { Assembly = assembly, Modifiers = Public, AliasedType = named };
        Label(single, "alias-single");
        Dependent(source.TypeParametersList, source.Scope, source, "type-dependent", refined.Predicate!);
        Dependent(alias.TypeParametersList, alias.Scope, alias, "alias-dependent", refined.Predicate!);
        source.FieldsList.Add(new Field("field", owned, OwnershipKind.Borrowed, Public) { DeclaringType = source, DeclarationNode = Node() });
        source.FieldsList.Add(new Field("static-field", ordinary, OwnershipKind.Frozen, Public with { IsStatic = true }) { DeclaringType = source, DeclarationNode = Node() });
        source.PropertiesList.Add(new Property("property", owned, Public) { DeclaringType = source, DeclarationNode = Node() });
        source.IndexersList.Add(new Indexer(tuple, [Param("index", refined)], Public) { DeclaringType = source, DeclarationNode = Node() });
        var body = Body(ordinary, owned, tuple, refined, "source");
        var method = new Method("method", tuple, [Param("p", refined), Param("named-ignored", named), Param("unbound-ignored", unbound)], Public)
        { DeclaringType = source, DeclarationNode = Node(), Body = body, DeclaredThisTier = ThisTier.Borrowed };
        source.MethodsList.Add(method);
        Dependent(method.TypeParametersList, source.Scope, source, "method-dependent", refined.Predicate!);
        source.MethodsList.Add(new Method("async", ownedTask, [], Public with { IsAsync = true }) { DeclaringType = source, DeclarationNode = Node() });
        source.OperatorsList.Add(new Operator(OperatorKind.Plus, tuple, [Param("left", owned), Param("right", refined)], Public with { IsStatic = true })
        { DeclaringType = source, DeclarationNode = Node() });
        source.ConstructorsList.Add(new Constructor("Source", source, [Param("ctor", refined)], Public) { DeclaringType = source, DeclarationNode = Node() });
        source.CastOperatorsList.Add(new CastOperator(tuple, Param("cast", refined), false, Public with { IsStatic = true })
        { DeclaringType = source, DeclarationNode = Node() });
        source.MethodsList.Add(new Method("no-declaration", ordinary, [Param("absent-node", refined)], Public) { DeclaringType = source });
        source.MethodsList.Add(new Method("derived", ordinary, [Param("derived-p", refined)], Public)
        { DeclaringType = source, DeclarationNode = Node(), IsDerivedClone = true });
        source.MethodsList.Add(new Method("specialized", ordinary, [Param("specialized-p", refined)], Public)
        { DeclaringType = source, DeclarationNode = Node(), SourceDeclaration = method });
        source.MethodsList.Add(new Method("projected-method", ordinary, [Param("projected-p", refined)], Public with { IsClrProjected = true })
        { DeclaringType = source, DeclarationNode = Node() });
        clone.MethodsList.Add(new Method("method", tuple, [Param("clone-p", refined)], Public)
        { DeclaringType = clone, DeclarationNode = method.DeclarationNode, Body = Body(ordinary, owned, tuple, refined, "clone") });
        var conversion = new CastOperator(clone, Param("conversion", source), false, Public with { IsStatic = true })
        {
            DeclaringType = clone, DeclarationNode = Node(), ClonesThrough = method,
            Body = Body(ordinary, owned, tuple, refined, "conversion"),
        };
        clone.CastOperatorsList.Add(conversion);
        projected.MethodsList.Add(new Method("projected-type-method", ordinary, [Param("projected-type-p", refined)], Public)
        { DeclaringType = projected, DeclarationNode = Node() });
        var extension = new ExtensionBlock("receiver", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { ResolvedReceiverType = source };
        Label(extension, "extension");
        var extended = new Method("extension", owned, [Param("extension-p", refined)], Public)
        { DeclarationNode = Node(), Body = Body(ordinary, owned, tuple, refined, "extension"), DeclaredThisTier = ThisTier.Frozen };
        extension.MethodsList.Add(extended);
        Dependent(extended.TypeParametersList, extension.Scope, null, "extension-dependent", refined.Predicate!);
        extension.MethodsList.Add(new Method("bodiless-extension", ordinary, [Param("bodiless-extension-p", refined)], Public) { DeclarationNode = Node() });
        extension.PropertiesList.Add(new Property("extension-property", owned, Public) { DeclarationNode = Node() });
        unit.Extensions.Add(extension);
        unit.Types.AddRange([ordinary, owned, source, clone, projected, alias, single]);
        foreach(var type in unit.Types) { _ = Model.RegisterType(type); }
        AddBoundary(MistAssemblyKind.Standard, "StandardControl");
        AddBoundary(MistAssemblyKind.Reference, "ReferenceControl");
        var foreign = new ClassType("Foreign", "Foreign", new Scope(null), null, TypeNode()) { Assembly = MistAssembly.Ambient, Modifiers = Public };
        MistAssembly.Ambient.CompilationUnits.Add(new CompilationUnit { SourcePath = "foreign-control.mist", Types = { foreign } });
        Label(foreign, "foreign-excluded");
        var types = SourceTypes.Of(Model).ToArray();
        var bodies = SourceBodies.Of(Model).ToArray();
        Whole = new AnalysisScope(types, bodies, SourceTypes.ExtensionsOf(Model).ToArray(), []);
        Scopes.Add(("conversion", new AnalysisScope([], bodies.Where(r => ReferenceEquals(r.Member, conversion)).ToArray(), [], [], true)));
        Scopes.Add(("program", new AnalysisScope(types.Where(t => !ReferenceEquals(t, clone)).ToArray(), bodies.Where(r => !ReferenceEquals(r.Owner, clone)).ToArray(), Whole.Extensions, [])));
        Scopes.Add(("clone", new AnalysisScope([clone], bodies.Where(r => ReferenceEquals(r.Owner, clone) && !ReferenceEquals(r.Member, conversion)).ToArray(), [], [], true)));
        Scopes.Add(("empty", new AnalysisScope([], [], [], [])));
        Catalog();
        MistAssembly.Ambient.CompilationUnits.Clear();
    }

    private void AddBoundary(MistAssemblyKind kind, string name)
    {
        var assembly = kind == MistAssemblyKind.Standard ? Model.AddStandardAssembly() : Model.AddReferenceAssembly(name, name);
        var type = Type(name, assembly);
        type.MethodsList.Add(new Method("boundary", type, [], Public) { DeclaringType = type, DeclarationNode = Node(path: name + ".mist") });
        assembly.CompilationUnits.Add(new CompilationUnit { SourcePath = name + ".mist", Types = { type } });
        Paths.Add(name + ".mist");
        _ = Model.RegisterType(type);
    }

    private ClassType Type(string name, MistAssembly assembly)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, TypeNode()) { Assembly = assembly, Modifiers = Public };
        Label(type, name);
        return type;
    }

    private RefinedType Refined(IMistType type, string name, bool anonymous)
    {
        var refined = new RefinedType(type, Node(), anonymous ? null : name) { Predicate = new RegexPattern(Node(), type, "[") };
        Label(refined, name);
        Label(refined.Predicate, name + "/predicate");
        return refined;
    }

    private void Dependent(List<TypeParameter> into, Scope scope, MistType? owner, string name, Pattern predicate)
    {
        var parameter = new TypeParameter(name, into.Count, scope, owner) { IsDependent = true, Domain = predicate.NarrowedType as MistType, Refinement = predicate };
        Label(parameter, name);
        into.Add(parameter);
    }

    private Parameter Param(string name, IMistType type)
    {
        var parameter = new Parameter(name, type) { DeclarationNode = new ParameterNode { Span = new(++offset, 1), Origin = Origin("probe.mist") } };
        Label(parameter, name);
        return parameter;
    }

    private Block Body(IMistType ordinary, IMistType owned, IMistType tuple, RefinedType refined, string label)
    {
        var local = new Method(label + "-local", owned, [Param(label + "-local-p", refined)], Public with { IsAsync = true })
        { DeclarationNode = Node(), Body = new Block(new BlockNode()) { Statements = [] } };
        Dependent(local.TypeParametersList, new Scope(null), null, label + "-local-dependent-ignored", refined.Predicate!);
        var moving = new TypeTestPattern(Node(), owned, new LocalVariable(label + "-move", owned)) { MovesScrutinee = true };
        var movingTuple = new TuplePattern(Node(), [], tuple, tuple, new LocalVariable(label + "-move-tuple", tuple)) { MovesScrutinee = true };
        var lambda = new LambdaExpression(Node(), [new LocalVariable(label + "-lambda-p", tuple)], null, new Block(new BlockNode()) { Statements = [] }, false, ordinary);
        return new Block(new BlockNode { Span = new(++offset, 1), Origin = Origin("probe.mist") })
        {
            Statements = [new LocalFunctionStatement(local, [new LocalVariable(label + "-local-p", refined)]),
                new LocalDeclarationStatement(new LocalVariable(label + "-written", ordinary) { WrittenOwnership = OwnershipKind.Owned, DeclarationNode = Node() }, null),
                new LocalDeclarationStatement(new LocalVariable(label + "-inferred-ignored", ordinary) { DeclarationNode = Node() }, null),
                new ExpressionStatement(lambda),
                new ExpressionStatement(new IsPatternExpression(Node(), new LiteralExpression(Node(), null, owned), moving, ordinary)),
                new ExpressionStatement(new IsPatternExpression(Node(), new LiteralExpression(Node(), null, tuple), movingTuple, ordinary))],
        };
    }

    internal void Label(object value, string label) { Labels.TryAdd(value, prefix + "/" + label); }
    internal SyntaxNode Node(string path = "probe.mist") { return new TrueLiteralExpressionPrimaryNode { Span = new(++offset, 1), Origin = Origin(path) }; }
    private BodyTypeTypeDeclarationNode TypeNode() { return new() { Span = new(++offset, 1), Origin = Origin("probe.mist") }; }
    private static ParsedOrigin Origin(string path) { return new(new SourceText(path, new string(' ', 8192))); }

    internal Prepared Prepare(AnalysisScope scope, DiagnosticBag diagnostics, string analyzer)
    {
        var nodes = new List<object>();
        var roots = new Dictionary<object, SourceRoot>(ReferenceEqualityComparer.Instance);
        foreach(var root in scope.Bodies)
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root)) { nodes.Add(node); roots[node] = root; }
        }
        var model = new AnalysisModel(Model, scope, Paths);
        AnalysisContext Context() { return new(Model, scope, nodes, roots, new Dictionary<object, Expression>(), Paths, diagnostics, analyzer, CloneConversionRefusals.None, model, Whole); }
        return new Prepared(Context(), Context, nodes, roots, model);
    }

    private void Catalog()
    {
        foreach(var type in Whole.Types)
        {
            Label(type, type.Name);
            if(type is not MemberType member) { continue; }
            foreach(var method in member.EnumerateDelegates()) { Label(method, type.Name + "/" + method.Name); }
            foreach(var root in Whole.Bodies.Where(root => ReferenceEquals(root.Owner, type)))
            {
                Label(root.Root, type.Name + "/body/" + ((Method?)root.Member)?.Name);
            }
        }
    }
}

sealed record Prepared(AnalysisContext Context, Func<AnalysisContext> Fresh, IReadOnlyList<object> Nodes, IReadOnlyDictionary<object, SourceRoot> Roots, AnalysisModel Model);
