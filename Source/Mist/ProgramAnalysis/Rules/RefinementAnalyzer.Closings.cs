using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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

    private static void JudgeClosing(AnalysisContext context, TypeParameter parameter, IMistType argument, Storm.Runtime.SyntaxNode at)
    {
        if(DependentFinding(parameter, argument) is not { } finding)
        {
            return;
        }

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
        AnalysisContext context, TypeParameter parameter, IMistType argument, Storm.Runtime.SyntaxNode at, IReadOnlyList<Expression> about)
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

    private void JudgeRelation(AnalysisContext context, TypeArgumentClosing closing, FactReading reading)
    {
        if(DependentFinding(closing.Parameter, closing.Argument) is not null
            || ((IHasTypeParameters?)closing.Parameter.DeclaringMethod ?? closing.Parameter.DeclaringType as IHasTypeParameters) is not { } declaring)
        {
            return;
        }

        var siblings = ClosingRelations.Site(closing.Closing, closing.BoundIn);
        foreach(var sibling in declaring.TypeParametersList)
        {
            siblings[sibling] = closing.Closing.Apply(sibling, interner: null);
        }

        if(ClosingRelations.Judge(
            FactState.Empty, reading, closing.Parameter, closing.Argument, siblings, filled => !filled.Any(argument => argument is CapturedValue),
            (ref FactState at, TypeParameter sibling, IMistType filled) => SlotReads.Value(ref at, reading, filled, null, sibling), budget)
            is not null and not Proven)
        {
            ReportRelation(context, closing.Parameter, closing.Argument, closing.Node);
        }
    }

    private static void ReportRelation(AnalysisContext context, TypeParameter parameter, IMistType argument, Storm.Runtime.SyntaxNode at)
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

        private void NeedReceived(FactState state, Expression receiver)
        {
            foreach(var (closing, at) in sites.ReceivedBy(receiver))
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
            TypeParameter forwarded when !(Demanded(forwarded)?.Values ?? Admitted.Everything).IsSubsetOf(required.Values)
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