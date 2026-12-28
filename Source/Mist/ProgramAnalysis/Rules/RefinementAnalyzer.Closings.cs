using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private static void JudgeSizes(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            var sequence = node switch
            {
                ArrayCreationExpression array => array.Type,
                StackallocExpression stack => stack.Type,
                _ => null,
            };

            if(sequence is not ConstructedType
                {
                    Definition: IHasTypeParameters { TypeParametersList: [_, var length] },
                    TypeArguments: [_, CapturedValue captured],
                })
            {
                continue;
            }

            var size = captured.Capture.Initializer;
            if(ArraySizes.Refuses(length, size.Type))
            {
                ReportUnassignable(context, length, captured, size.Node, [size]);
            }
        }
    }

    private bool RefuseClosing(AnalysisContext context, TypeArgumentClosing closing, FactState state, FactReading reading)
    {
        var parameter = closing.Parameter;
        var argument = closing.Argument;
        var finding = DependentFinding(parameter, argument);

        if(finding == ProgramAnalysisDiagnostics.DependentForwardUnproven || ClosingRelations.Of(parameter) is not null)
        {
            foreach(var enclosing in ClosingRelations.EnclosingParameters(closing.BoundIn).Where(slot => slot.IsDependent && !slot.IsPack))
            {
                _ = SlotReads.Value(ref state, reading, enclosing, null, enclosing);
            }

            state = WithDeclarationFacts(state, closing.BoundIn, reading);
        }

        if(finding is null || (finding == ProgramAnalysisDiagnostics.DependentForwardUnproven && ProvesForwarded(state, reading, parameter, argument, budget)))
        {
            return RefuseRelation(context, closing, state, reading);
        }

        ReportClosingFinding(context, parameter, argument, closing.Node, finding);
        return true;
    }

    private static FactState WithDeclarationFacts(FactState state, Scope? boundIn, FactReading reading)
    {
        var declarations = new Stack<MemberScope>();
        for(var scope = boundIn; scope is not null; scope = scope.Parent)
        {
            if(scope is MemberScope { Parameters.Count: > 0 } member)
            {
                declarations.Push(member);
            }
        }

        while(declarations.TryPop(out var member))
        {
            state = WithParameterFacts(state, member.Parameters, reading);
        }

        return state;
    }

    private static FactState WithParameterFacts(FactState state, IReadOnlyList<Parameter> parameters, FactReading reading)
    {
        var contracts = parameters.Where(HasRelationalContract).ToList();
        if(contracts.Count == 0)
        {
            return state;
        }

        // Mutable parameters name a separate snapshot in each declaration's entry contract.
        var declared = ImmutableEntry(state);
        foreach(var parameter in contracts)
        {
            if(declared.Bindings.Get(parameter) is { } supplied)
            {
                reading.AddSymbols(ref declared, supplied, parameter.Type);
            }
            else
            {
                _ = reading.Symbol(ref declared, new SymbolicBound(parameter.Name, ComparisonKind.Equal) { Named = parameter });
            }
        }

        var bindings = state.Bindings;
        foreach(var holder in declared.Bindings.Order.Where(ImmutableHolder))
        {
            bindings = bindings.Set(holder, declared.Bindings.Values[holder]);
        }

        return state with { Bag = declared.Bag, Bindings = bindings };
    }

    private static bool HasRelationalContract(Parameter parameter)
    {
        return (Requirement.OfType(parameter.Type) ?? Requirement.OfReal(parameter.Type)) is { Bounds.Length: > 0 };
    }

    private static void ReportClosingFinding(AnalysisContext context, TypeParameter parameter, IMistType argument, SyntaxNode at, MistDiagnostic finding)
    {
        if(finding == ProgramAnalysisDiagnostics.DependentArgumentNotAssignable)
        {
            ReportUnassignable(context, parameter, argument, at, []);
        }
        else if(finding == ProgramAnalysisDiagnostics.DependentForwardNotConvertible && argument is TypeParameter { Domain: { } from } source)
        {
            context.Report(
                finding, at, [], new NameValue(source.Name), DiagnosticSnapshot.Type(from),
                Owner(source), OwnerName(source), new NameValue(parameter.Name), DiagnosticSnapshot.Type(parameter.Domain!), Owner(parameter), OwnerName(parameter));
        }
        else if(finding == ProgramAnalysisDiagnostics.DependentForwardUnproven && argument is TypeParameter forwarded)
        {
            var stamped = SlotReads.IsStamped(parameter);
            var own = stamped ? Requirement.Refined(forwarded.Domain!)?.Name : Demanded(forwarded)?.Values.ToString();
            var known = own is null ? "an unconstrained parameter" : $"'{own}'";
            var required = stamped ? TypeDisplay.Mist(parameter.Domain!) : Demanded(parameter)!.Values.ToString();

            context.Report(finding, at, [], new NameValue(forwarded.Name), new NameValue(parameter.Name), new NameValue(known), new NameValue(required));
        }
        else if(argument is LiftedType lifted && Demanded(parameter) is { } constraint)
        {
            context.Report(
                finding, at, [], new NameValue(DependentDomains.Spell(lifted.Value)), new NameValue(constraint.Values.ToString()), new NameValue(parameter.Name));
        }
    }

    private static void ReportUnassignable(
        AnalysisContext context, TypeParameter parameter, IMistType argument, SyntaxNode at, IReadOnlyList<Expression> about)
    {
        context.Report(
            ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, at, about,
            new OptionalValue(SlotKind.Type, argument is LiftedType or CapturedValue ? null : DiagnosticSnapshot.Type(argument)),
            new OptionalValue(SlotKind.Name, argument switch
            {
                LiftedType lifted => new NameValue(DependentDomains.Spell(lifted.Value)),
                CapturedValue captured => new NameValue(captured.WrittenName),
                _ => null,
            }),
            argument is CapturedValue runtime ? DiagnosticSnapshot.Type(runtime.Capture.Initializer.Type) : ArgumentDomain(context, argument),
            new NameValue(parameter.Name), DiagnosticSnapshot.Type(parameter.Domain!));
    }

    private bool RefuseRelation(AnalysisContext context, TypeArgumentClosing closing, FactState state, FactReading reading)
    {
        if(ClosingRelations.Of(closing.Parameter) is null
            || ((IHasTypeParameters?)closing.Parameter.DeclaringMethod ?? closing.Parameter.DeclaringType as IHasTypeParameters) is not { } declaring)
        {
            return false;
        }

        var siblings = ClosingRelations.Site(closing.Closing, closing.BoundIn);
        foreach(var sibling in declaring.TypeParametersList)
        {
            siblings[sibling] = closing.Closing.Apply(sibling, interner: null);
        }

        if(ClosingRelations.Judge(
            state, reading, closing.Parameter, closing.Argument, siblings, filled => !filled.Any(argument => argument is CapturedValue),
            (ref FactState at, TypeParameter sibling, IMistType filled) => SlotReads.Value(ref at, reading, filled, null, sibling), budget)
            is not null and not Proven)
        {
            ReportRelation(context, closing.Parameter, closing.Argument, closing.Node);
            return true;
        }

        return false;
    }

    private static bool ProvesForwarded(FactState state, FactReading reading, TypeParameter parameter, IMistType argument, Budget budget)
    {
        if(SlotReads.Value(ref state, reading, argument, null, parameter) is not { } term)
        {
            return false;
        }

        if(parameter.Domain is { } domain && SlotReads.IsStamped(parameter))
        {
            return SlotReads.ProvesStamped(state, term, domain);
        }

        return Demanded(parameter) is { } required
            && Chain.Prove(state.Bag, [.. ContractReader.Intervals(required.Values.Not(), term)], term.Variables.ToHashSet(), budget) is Proven;
    }

    private sealed class WrittenClosings(
        IReadOnlyList<TypeArgumentClosing> closings, IEnumerable<FlowGraph> graphs, Func<TypeArgumentClosing, FactState, bool> refuse)
    {
        private readonly Dictionary<FlowGraph, Dictionary<FlowSite, List<LocatedClosing>>> sites = Locate(closings, graphs);
        private readonly HashSet<TypeArgumentClosing> judged = new(ReferenceEqualityComparer.Instance);
        private readonly ImmutableDictionary<SyntaxNode, ImmutableList<TypeArgumentClosing>>.Builder refusals =
            ImmutableDictionary.CreateBuilder<SyntaxNode, ImmutableList<TypeArgumentClosing>>(ReferenceEqualityComparer.Instance);

        public ImmutableDictionary<SyntaxNode, ImmutableList<TypeArgumentClosing>> Refusals => refusals.ToImmutable();

        public void JudgeUnplaced()
        {
            var placed = new HashSet<TypeArgumentClosing>(
                sites.Values.SelectMany(inGraph => inGraph.Values).SelectMany(at => at).Select(located => located.Closing),
                ReferenceEqualityComparer.Instance);
            foreach(var closing in closings.Where(closing => !placed.Contains(closing)))
            {
                Judge(closing, FactFlow.Nothing, anchor: null);
            }
        }

        public bool HasSitesInOrBelow(FlowGraph graph)
        {
            return sites.Count != 0 && (sites.ContainsKey(graph) || graph.Nested.Values.Any(HasSitesInOrBelow));
        }

        public void JudgeIn(FlowGraph graph, FlowSolution<FactState> solution)
        {
            if(!sites.TryGetValue(graph, out var placed))
            {
                return;
            }

            solution.ReplaySites(placed.Keys, FactFlow.Nothing, (site, state) =>
            {
                foreach(var (syntax, closing) in placed[site])
                {
                    Judge(closing, state, syntax);
                }
            });
        }

        public void JudgeRemaining()
        {
            foreach(var closing in closings)
            {
                if(!judged.Contains(closing))
                {
                    Judge(closing, FactFlow.Nothing, anchor: null);
                }
            }
        }

        private void Judge(TypeArgumentClosing closing, FactState state, SyntaxNode? anchor)
        {
            _ = judged.Add(closing);
            if(!refuse(closing, state))
            {
                return;
            }

            for(var syntax = closing.Node; syntax is not null; syntax = syntax.Parent)
            {
                refusals[syntax] = refusals.TryGetValue(syntax, out var at) ? at.Add(closing) : [closing];
                if(ReferenceEquals(syntax, anchor))
                {
                    break;
                }
            }
        }

        private sealed record LocatedClosing(SyntaxNode Anchor, TypeArgumentClosing Closing);

        private static Dictionary<FlowGraph, Dictionary<FlowSite, List<LocatedClosing>>> Locate(
            IEnumerable<TypeArgumentClosing> closings, IEnumerable<FlowGraph> graphs)
        {
            var needed = closings.Where(closing => ClosingRelations.Of(closing.Parameter) is not null
                || (closing.Argument is TypeParameter
                    && DependentFinding(closing.Parameter, closing.Argument) == ProgramAnalysisDiagnostics.DependentForwardUnproven)).ToList();
            var located = new Dictionary<FlowGraph, Dictionary<FlowSite, List<LocatedClosing>>>();
            if(needed.Count == 0)
            {
                return located;
            }

            var anchors = new Dictionary<SyntaxNode, (FlowGraph Graph, FlowSite Site)>(ReferenceEqualityComparer.Instance);
            foreach(var graph in WithNested(graphs))
            {
                foreach(var (syntax, site) in graph.SyntaxSites)
                {
                    _ = anchors.TryAdd(syntax, (graph, site));
                }
            }

            foreach(var closing in needed)
            {
                for(var syntax = closing.Node; syntax is not null; syntax = syntax.Parent)
                {
                    if(!anchors.TryGetValue(syntax, out var anchor))
                    {
                        continue;
                    }

                    if(!located.TryGetValue(anchor.Graph, out var sites))
                    {
                        located[anchor.Graph] = sites = [];
                    }

                    if(!sites.TryGetValue(anchor.Site, out var at))
                    {
                        sites[anchor.Site] = at = [];
                    }

                    at.Add(new LocatedClosing(syntax, closing));
                    break;
                }
            }

            return located;
        }

        private static IEnumerable<FlowGraph> WithNested(IEnumerable<FlowGraph> graphs)
        {
            foreach(var graph in graphs)
            {
                foreach(var nested in WithNested(graph.Nested.Values))
                {
                    yield return nested;
                }

                yield return graph;
            }
        }
    }

    private static void ReportRelation(AnalysisContext context, TypeParameter parameter, IMistType argument, SyntaxNode at)
    {
        var relation = new NameValue(RefinementFindings.Describe(ClosingRelations.Of(parameter)!));

        if(argument is TypeParameter forwarded)
        {
            context.Report(
                ProgramAnalysisDiagnostics.DependentForwardUnproven, at, [], new NameValue(forwarded.Name), new NameValue(parameter.Name),
                new NameValue(Demanded(forwarded) is { } own ? $"'{RefinementFindings.Describe(own)}'" : "an unconstrained parameter"), relation);
            return;
        }

        context.Report(
            ProgramAnalysisDiagnostics.DependentArgumentViolated, at, [],
            new NameValue(argument switch
            {
                LiftedType lifted => DependentDomains.Spell(lifted.Value),
                ParameterValue held => held.Parameter.Name,
                CapturedValue captured => captured.WrittenName,
                _ => TypeDisplay.Mist(argument),
            }),
            relation, new NameValue(parameter.Name));
    }

    private sealed partial class Proving
    {
        private void NeedRelations(FactState state, SlotCapture capture)
        {
            if(sites.ClosingOf(capture) is not { } closing)
            {
                return;
            }

            foreach(var (parameter, argument) in closing)
            {
                var proof = ClosingRelations.Judge(
                    state, factReading, parameter, argument, closing,
                    filled => (filled[0] is not CapturedValue own || !ReferenceEquals(own.Capture, capture))
                        && filled.Any(argument => argument is CapturedValue named && ReferenceEquals(named.Capture, capture))
                        && filled.All(argument => argument is not CapturedValue other || ReferenceEquals(other.Capture, capture) || Readable(state, other.Capture)),
                    (ref FactState at, TypeParameter sibling, IMistType filled) => filled is CapturedValue named && ReferenceEquals(named.Capture, capture)
                        ? factReading.Read(ref at, capture.Initializer)
                        : Sibling(ref at, sibling, filled),
                    budget);

                if(proof is not null and not Proven)
                {
                    var argued = argument is CapturedValue own ? own.Capture : capture;
                    ReportRelation(context, parameter, argument, sites.SiteOf(argued) ?? argued.Initializer.Node);
                }
            }
        }

        private void NeedReceived(FactState state, IReadOnlyDictionary<TypeParameter, IMistType> closing, SyntaxNode at)
        {
            foreach(var (parameter, argument) in closing)
            {
                var proof = ClosingRelations.Judge(
                    state, factReading, parameter, argument, closing,
                    filled => filled[0] is not CapturedValue && filled.Any(argument => argument is CapturedValue named && !sites.Declares(named.Capture))
                        && filled.All(argument => argument is not CapturedValue other || Readable(state, other.Capture)),
                    Sibling, budget);

                if(proof is not null and not Proven)
                {
                    ReportRelation(context, parameter, argument, at);
                }
            }
        }

        private bool Later(FactState state, SlotCapture capture, SymbolicBound bound)
        {
            return sites.ClosingOf(capture) is { } closing && ClosingRelations.Named(bound).Exists(name => closing.TryGetValue(name, out var filled)
                && filled is CapturedValue other && !ReferenceEquals(other.Capture, capture) && !Readable(state, other.Capture));
        }

        private bool Readable(FactState state, SlotCapture capture)
        {
            return state.Bindings.Get(capture) is not null || !sites.Declares(capture);
        }

        private Term? Sibling(ref FactState state, TypeParameter sibling, IMistType filled)
        {
            return filled is CapturedValue { Capture: var held } && !sites.Declares(held)
                ? factReading.Read(ref state, held.Initializer)
                : SlotReads.Value(ref state, factReading, filled, null, sibling);
        }
    }

    private static TypeValue ArgumentDomain(AnalysisContext context, IMistType argument)
    {
        var spelling = argument is LiftedType lifted ? DependentDomains.TypeOfValue(lifted.Value) : WellKnownTypes.Type.Name;
        var known = spelling switch
        {
            "bool" => WellKnownTypes.Boolean,
            "char" => WellKnownTypes.Char,
            "int" => WellKnownTypes.Int32,
            "uint" => WellKnownTypes.UInt32,
            "long" => WellKnownTypes.Int64,
            "ulong" => WellKnownTypes.UInt64,
            _ => WellKnownTypes.Type,
        };

        return context.Model.TypesByFQN.TryGetValue(known.FullyQualifiedName, out var type)
            ? DiagnosticSnapshot.Type(type, spelling)
            : new TypeValue(known.FullyQualifiedName, spelling);
    }

    public static MistDiagnostic? DependentFinding(TypeParameter parameter, IMistType argument)
    {
        if(DomainFinding(parameter, argument) is { } mismatch)
        {
            return mismatch;
        }

        if(argument is TypeParameter { IsDependent: true, Domain: { } from } && parameter.Domain is { } domain && SlotReads.IsStamped(parameter)
            && !RefinementClosings.StampedTypeFits(from, domain))
        {
            return ProgramAnalysisDiagnostics.DependentForwardUnproven;
        }

        if(Demanded(parameter) is not { } required || required.Values.IsEverything)
        {
            return null;
        }

        return argument switch
        {
            LiftedType lifted when Known(lifted) is { } values && !values.IsSubsetOf(required.Values)
                => ProgramAnalysisDiagnostics.DependentArgumentViolated,
            TypeParameter { DomainResolutionFailed: false } forwarded
                when !(Demanded(forwarded)?.Values ?? Admitted.Everything).IsSubsetOf(required.Values)
                => ProgramAnalysisDiagnostics.DependentForwardUnproven,
            _ => null,
        };
    }

    public static MistDiagnostic? DomainFinding(TypeParameter parameter, IMistType argument)
    {
        if(parameter is not { IsDependent: true, IsPack: false, Domain: { } domain } || DependentDomains.Primitive(domain) is null)
        {
            return null;
        }

        return argument switch
        {
            RefinementArgument refinement => RefinementClosings.LiesInDomain(refinement, domain) ? null : ProgramAnalysisDiagnostics.DependentArgumentNotAssignable,
            ErrorType or UnknownType or UnknownValueType => null,
            CapturedValue captured => Fills(parameter, OperatorAdmissibility.Underlying(captured.Capture.Initializer.Type), domain)
                ? null : ProgramAnalysisDiagnostics.DependentArgumentNotAssignable,
            ParameterValue held => Fills(parameter, OperatorAdmissibility.Underlying(held.Parameter.Type), domain)
                ? null : ProgramAnalysisDiagnostics.DependentArgumentNotAssignable,
            LiftedType lifted => DependentDomains.Holds(domain, lifted.Value) ? null : ProgramAnalysisDiagnostics.DependentArgumentNotAssignable,
            TypeParameter { IsDependent: true, IsPack: false, Domain: null } => null,
            TypeParameter { IsDependent: true, IsPack: false, Domain: { } from }
                => DependentDomains.Forwards(from, domain) ? null : ProgramAnalysisDiagnostics.DependentForwardNotConvertible,
            _ => ProgramAnalysisDiagnostics.DependentArgumentNotAssignable,
        };
    }

    private static bool Fills(TypeParameter parameter, IMistType value, IMistType domain)
    {
        return DependentDomains.Forwards(value, domain) || ArraySizes.Fills(parameter, value);
    }

    // Only ulong's upper half is boxed as a ulong, and long.MaxValue is the top every interval saturates at.
    private static Admitted? Known(LiftedType lifted)
    {
        return lifted.Value is ulong ? Admitted.Exactly(long.MaxValue) : Requirement.ValuesOf(lifted);
    }

    private static OptionalValue Owner(TypeParameter parameter)
    {
        return new OptionalValue(SlotKind.Type, parameter.DeclaringType is { } owner ? DiagnosticSnapshot.Type(owner) : null);
    }

    private static OptionalValue OwnerName(TypeParameter parameter)
    {
        return new OptionalValue(SlotKind.Name, parameter.DeclaringType is null ? new NameValue(parameter.Name) : null);
    }

    private static Requirement? Demanded(TypeParameter parameter)
    {
        var declared = Requirement.Of(parameter.Refinement);
        var domain = parameter.Domain is { } type ? Requirement.OfType(type) : null;

        return (declared, domain) switch
        {
            (null, null) => null,
            ({ } only, null) => only,
            (null, { } alone) => alone,
            ({ } both, { } and) => both.And(and),
        };
    }
}