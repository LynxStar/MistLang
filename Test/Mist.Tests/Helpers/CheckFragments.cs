using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

// A whole program made by hand for the assembled check: each method added here is a body of the scope an analysis
// context is built over, so the results and the analyzer run as a compile runs them and nothing is parsed.
internal sealed class CheckFragments
{
    private readonly List<MistType> types = [];
    private readonly List<SourceRoot> bodies = [];

    public CheckFragments()
    {
        types.AddRange([.. U.F.Types, U.Gauge, U.Meter, U.Blade]);
    }

    public UsesFragments U { get; } = new();

    public AnalysisScope Program => new(types, bodies, [], []);

    public ThisExpression This => new(HandBuiltModel.Node(), U.Gauge);

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static LocalVariable Lent(string name, string tier, IMistType type, bool isFailed = false)
    {
        var modifier = LendFragments.Tier(tier);

        return new LocalVariable(name, type)
        {
            Parameter = new Parameter(name, type, modifier),
            Ownership = modifier.Ownership,
            IsRef = modifier.IsRef,
            IsReadonly = modifier.IsReadonly,
            IsFailed = isFailed,
        };
    }

    public Method On(string name, params Statement[] body)
    {
        return Method(name, default, body, []);
    }

    public Method Static(string name, LocalVariable[] parameters, params Statement[] body)
    {
        return Method(name, new MemberModifiers { IsStatic = true }, body, parameters);
    }

    public Method Leveled(string name, ThisTier written, params Statement[] body)
    {
        var method = Method(name, default, body, []);
        method.DeclaredThisTier = written;

        return method;
    }

    public Method Clone(ConcreteType owner, Expression returned)
    {
        var clone = new Method("Clone", owner, [], default) { DeclaringType = owner, Body = HandBuiltModel.Block(new ReturnStatement(returned, owner)) };
        owner.MethodsList.Add(clone);
        bodies.Add(new SourceRoot(clone.Body, owner, MistAssembly.Synthetic, clone));

        return clone;
    }

    public Property Getter(string name, params Statement[] body)
    {
        var property = new Property(name, U.F.Int32, default) { DeclaringType = U.Gauge, Getter = new PropertyAccessor { Body = HandBuiltModel.Block(body) } };
        U.Gauge.PropertiesList.Add(property);
        bodies.Add(new SourceRoot(property.Getter.Body, U.Gauge, MistAssembly.Synthetic, property));

        return property;
    }

    public Indexer Indexed(params Statement[] body)
    {
        var indexer = new Indexer(U.F.Int32, [new Parameter("i", U.F.Int32)], default) { DeclaringType = U.Gauge, Getter = new PropertyAccessor { Body = HandBuiltModel.Block(body) } };
        U.Gauge.IndexersList.Add(indexer);
        bodies.Add(new SourceRoot(indexer.Getter.Body, U.Gauge, MistAssembly.Synthetic, indexer));

        return indexer;
    }

    public Field Initialized(string name, Expression initializer)
    {
        var field = OwnedSlotFragments.Hold(U.Gauge, name, initializer.Type);
        field.Initializer = initializer;
        bodies.Add(new SourceRoot(initializer, U.Gauge, MistAssembly.Synthetic, field));

        return field;
    }

    public SourceRoot Default(Expression value)
    {
        var root = new SourceRoot(value, U.Gauge, MistAssembly.Synthetic, null);
        bodies.Add(root);

        return root;
    }

    public OwnershipResults Results()
    {
        return OwnershipResults.Of(Context(new DiagnosticBag(), []));
    }

    public OwnershipResults Results(Func<object, Promise> promised, FlowGraphs? graphs = null)
    {
        return OwnershipResults.Of(graphs ?? new FlowGraphs(), Program, U.F.Model.Interner, new CloneDerivation(types), promised);
    }

    public IReadOnlyList<Diagnostic> Analyze(params Method[] judged)
    {
        var diagnostics = new DiagnosticBag();
        new OwnershipCheckAnalyzer().Analyze(Context(diagnostics, judged));

        return diagnostics.ToImmutableArray();
    }

    private Method Method(string name, MemberModifiers modifiers, Statement[] body, LocalVariable[] parameters)
    {
        var method = new Method(name, U.F.Int32, [.. parameters.Select(parameter => parameter.Parameter!)], modifiers) { DeclaringType = U.Gauge, Body = HandBuiltModel.Block(body) };
        U.Gauge.MethodsList.Add(method);
        bodies.Add(new SourceRoot(method.Body, U.Gauge, MistAssembly.Synthetic, method));

        return method;
    }

    private AnalysisContext Context(DiagnosticBag diagnostics, Method[] judged)
    {
        var scope = judged.Length == 0 ? Program : Program with { Bodies = [.. bodies.Where(body => judged.Any(method => ReferenceEquals(method, body.Member)))] };
        var roots = new Dictionary<object, SourceRoot>(ReferenceEqualityComparer.Instance);

        foreach(var body in scope.Bodies)
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(body.Root))
            {
                roots[node] = body;
            }
        }

        return new AnalysisContext(
            U.F.Model.Model, scope, [.. roots.Keys], roots, new Dictionary<object, Expression>(ReferenceEqualityComparer.Instance),
            new HashSet<string>(StringComparer.Ordinal) { "hand-built.mist" }, diagnostics, new OwnershipCheckAnalyzer().Id, CloneConversionRefusals.None, new FlowGraphs(), program: Program);
    }
}