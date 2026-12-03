using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    public OwnershipResults Results()
    {
        return OwnershipResults.Of(Context(new DiagnosticBag()));
    }

    public IReadOnlyList<Diagnostic> Analyze()
    {
        var diagnostics = new DiagnosticBag();
        new OwnershipCheckAnalyzer().Analyze(Context(diagnostics));

        return diagnostics.ToImmutableArray();
    }

    private Method Method(string name, MemberModifiers modifiers, Statement[] body, LocalVariable[] parameters)
    {
        var method = new Method(name, U.F.Int32, [.. parameters.Select(parameter => parameter.Parameter!)], modifiers) { DeclaringType = U.Gauge, Body = HandBuiltModel.Block(body) };
        U.Gauge.MethodsList.Add(method);
        bodies.Add(new SourceRoot(method.Body, U.Gauge, MistAssembly.Synthetic, method));

        return method;
    }

    private AnalysisContext Context(DiagnosticBag diagnostics)
    {
        var roots = new Dictionary<object, SourceRoot>(ReferenceEqualityComparer.Instance);

        foreach(var body in bodies)
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(body.Root))
            {
                roots[node] = body;
            }
        }

        return new AnalysisContext(
            U.F.Model.Model, Program, [.. roots.Keys], roots, new Dictionary<object, Expression>(ReferenceEqualityComparer.Instance),
            new HashSet<string>(StringComparer.Ordinal) { "hand-built.mist" }, diagnostics, new OwnershipCheckAnalyzer().Id, CloneConversionRefusals.None);
    }
}