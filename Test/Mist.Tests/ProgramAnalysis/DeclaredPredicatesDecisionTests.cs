using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The rule tests prove each declaration site is enumerated; these pin what the enumeration says
/// about the site. <see cref="PredicateSite"/> owner, assembly and reach decide which members a
/// predicate may read, and its kind and name, like the constrained name, are spelled in the
/// findings, so a site reported under another declaration's identity misattributes every finding.
/// </summary>
[Trait("Tier", "2")]
public sealed class DeclaredPredicatesDecisionTests
{
    private static readonly MistAssembly Library = new("Library", MistAssemblyKind.Reference);

    [Theory]
    [InlineData("alias", "Low", "type alias", "Low", Accessibility.Private, "Low", "Library", "Int32")]
    [InlineData("type-dependent-parameter", "Size", "type", "Sink", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("method-parameter", "value", "method", "Take", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("method-dependent-parameter", "Count", "method", "Take", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("constructor-parameter", "start", "constructor", "Sink", Accessibility.Private, "Sink", "Library", "Int32")]
    [InlineData("operator-parameter", "right", "method", "op_Addition", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("conversion-parameter", "source", "method", "op_Explicit_Sink", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("indexer-parameter", "key", "indexer", "this", Accessibility.Internal, "Sink", "Library", "Int32")]
    [InlineData("extension-method-parameter", "value", "method", "Clamp", Accessibility.Internal, null, "<synthetic>", "Int32")]
    [InlineData("bodiless-extension-method-parameter", "value", "method", "Clamp", Accessibility.Internal, null, null, "Int32")]
    [InlineData("local-function-parameter", "value", "local function", "Step", Accessibility.Private, "Probe", "<synthetic>", "Int32")]
    public void EachSiteIsReportedUnderItsOwnDeclaration(
        string site, string constrained, string kind, string name, Accessibility reach, string? owner, string? assembly, string refines)
    {
        var fragment = new DeclarationFragments();
        var predicate = Declare(fragment, site);

        var declared = Assert.Single(Enumerate(fragment));

        Assert.Same(predicate, declared.Predicate);
        Assert.Equal(constrained, declared.Constrained);
        Assert.Equal(refines, declared.Refines?.Name);
        Assert.Equal(kind, declared.Site.Kind);
        Assert.Equal(name, declared.Site.Name);
        Assert.Equal(reach, declared.Site.Reach);
        Assert.Equal(owner, declared.Site.Owner?.Name);
        Assert.Equal(assembly, declared.Site.Assembly?.Name);
    }

    [Fact]
    public void APredicateDeclaredOnceIsEnumeratedOnceWhereverItsTypeIsWritten()
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var low = HandBuiltModel.Refined(integer, "Low");
        low.Predicate = Positive(integer);
        var alias = fragment.Alias("Low", low);
        var sink = fragment.Class("Sink");
        var unrefined = DeclarationFragments.Parameter(sink, sink.Scope, "T");
        _ = DeclarationFragments.Method(sink, "Take", integer, low, integer, unrefined);
        var block = new ExtensionBlock("self", "Refusal", new Scope(null), null) { ResolvedReceiverType = integer };
        block.MethodsList.Add(new Method("Clamp", integer, [new Parameter("value", low)], DeclarationFragments.Public));
        fragment.Extensions.Add(block);

        var declared = Assert.Single(Enumerate(fragment));

        Assert.Same(low.Predicate, declared.Predicate);
        Assert.Same(alias, declared.Site.Owner);
        Assert.Equal("type alias", declared.Site.Kind);
    }

    private static List<DeclaredPredicate> Enumerate(DeclarationFragments fragment)
    {
        var capture = new Capture();
        Assert.Empty(fragment.Run(capture));
        return capture.Declared;
    }

    private static Pattern Declare(DeclarationFragments fragment, string site)
    {
        var integer = fragment.Built.Type("Int32");
        var predicate = Positive(integer);
        var refined = HandBuiltModel.Refined(integer);
        refined.Predicate = predicate;
        var visible = DeclarationFragments.Public;
        var sink = fragment.Class("Sink", access: Accessibility.Internal);
        sink.Assembly = Library;

        switch(site)
        {
            case "alias":
                {
                    var vault = fragment.Class("Vault", access: Accessibility.Private);
                    vault.Assembly = Library;
                    var low = HandBuiltModel.Refined(integer, "Low");
                    low.Predicate = predicate;
                    fragment.Alias("Low", low, vault).Assembly = Library;
                    break;
                }

            case "type-dependent-parameter":
                Dependent(sink, sink.Scope, "Size", integer, predicate);
                break;

            case "method-parameter":
                sink.MethodsList.Add(new Method("Take", integer, [new Parameter("value", refined)], visible) { DeclaringType = sink });
                break;

            case "method-dependent-parameter":
                {
                    var take = new Method("Take", integer, [], visible) { DeclaringType = sink };
                    Dependent(take, sink.Scope, "Count", integer, predicate);
                    sink.MethodsList.Add(take);
                    break;
                }

            case "constructor-parameter":
                sink.ConstructorsList.Add(new Constructor("Sink", sink, [new Parameter("start", refined)],
                    visible with { Accessibility = Accessibility.Private }));
                break;

            case "operator-parameter":
                sink.OperatorsList.Add(new Operator(OperatorKind.Plus, sink, [new Parameter("left", sink), new Parameter("right", refined)],
                    visible with { IsStatic = true }));
                break;

            case "conversion-parameter":
                sink.CastOperatorsList.Add(new CastOperator(sink, new Parameter("source", refined), false, visible with { IsStatic = true }));
                break;

            case "indexer-parameter":
                sink.IndexersList.Add(new Indexer(integer, [new Parameter("key", refined)], visible));
                break;

            case "extension-method-parameter" or "bodiless-extension-method-parameter":
                {
                    var body = site == "extension-method-parameter" ? HandBuiltModel.Block() : null;
                    var clamp = new Method("Clamp", integer, [new Parameter("value", refined)], visible with { Accessibility = Accessibility.Internal })
                    {
                        Body = body,
                    };
                    var block = new ExtensionBlock("self", "Refusal", new Scope(null), null) { ResolvedReceiverType = sink };
                    block.MethodsList.Add(clamp);
                    fragment.Extensions.Add(block);
                    fragment.Root = body;
                    break;
                }

            default:
                {
                    var step = new Method("Step", integer, [new Parameter("value", refined)], visible) { Body = HandBuiltModel.Block() };
                    fragment.Owner = fragment.Class("Probe");
                    fragment.Owner.Assembly = Library;
                    fragment.Root = HandBuiltModel.Block(new LocalFunctionStatement(step, []));
                    break;
                }
        }

        return predicate;
    }

    private static void Dependent(IHasTypeParameters owner, Scope scope, string name, ClassType domain, Pattern predicate)
    {
        var parameter = DeclarationFragments.Parameter(owner, scope, name);
        parameter.Domain = domain;
        parameter.IsDependent = true;
        parameter.Refinement = predicate;
    }

    private static ComparisonPattern Positive(IMistType integer)
    {
        return new ComparisonPattern(HandBuiltModel.Node(30), integer, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 0L));
    }

    private sealed class Capture : IProgramAnalyzer
    {
        public List<DeclaredPredicate> Declared { get; private set; } = [];

        public string Id => "declared-predicates-capture";

        public void Analyze(AnalysisContext context)
        {
            Declared = [.. DeclaredPredicates.Of(context)];
        }
    }
}