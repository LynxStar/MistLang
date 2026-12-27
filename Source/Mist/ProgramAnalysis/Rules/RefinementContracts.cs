using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal static class RefinementContracts
{
    public static MistDiagnostic? ReturnFinding(
        IMistType produced, IMistType promised, bool byReference = false, Admitted? lifted = null, SymbolCorrespondence? symbols = null)
    {
        return (byReference ? ContractImplication.Invariant(produced, promised, symbols) : ContractImplication.Proves(produced, promised, lifted, symbols))
            ? null : ProgramAnalysisDiagnostics.RefinementReturnUnproven;
    }

    public static MistDiagnostic? ParameterFinding(IMistType promised, IMistType demanded, bool byReference = false, SymbolCorrespondence? symbols = null)
    {
        var proven = byReference ? ContractImplication.Invariant(promised, demanded, symbols)
            : RealRequirement.OfType(demanded) is { } realDemanded
            ? (RealRequirement.OfType(promised) ?? RealSet.Everything(realDemanded.Kind)).IsSubsetOf(realDemanded)
            : Requirement.OfType(demanded) is { } required
            ? (Requirement.OfType(promised)?.Values ?? Admitted.Everything).IsSubsetOf(required.Values)
                && (required.Bounds.Length == 0 || ContractImplication.Proves(promised, demanded, symbols: symbols))
            : ContractImplication.Proves(promised, demanded, symbols: symbols);
        return proven ? null : ProgramAnalysisDiagnostics.ConstraintStrengthened;
    }

    public static MistDiagnostic? SetterFinding(IMistType promised, IMistType demanded, SymbolCorrespondence? symbols = null)
    {
        return ContractImplication.Proves(promised, demanded, symbols: symbols) ? null : ProgramAnalysisDiagnostics.ConstraintStrengthened;
    }

    public static void Judge(AnalysisContext context, ConcreteType concrete, LiftedReturns lifted)
    {
        if(concrete.DeclarationNode is not { } at)
        {
            return;
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        var interner = context.Model.TypeInterner;
        var judged = ConformanceAnalyzer.ReachedTypes(concrete.BaseAbstractTypes, interner, concrete)
            .Select(reached => Conformed.Of(context.Graphs.Clones, reached, concrete, fillers, null, at, interner))
            .ToList();
        var reached = concrete.BaseAbstractTypes.Select(type => type.FullyQualifiedName).ToHashSet(StringComparer.Ordinal);

        foreach(var conformance in concrete.ConformancesList)
        {
            if(!reached.Add(conformance.AbstractType.FullyQualifiedName))
            {
                continue;
            }

            judged.AddRange(ConformanceAnalyzer.ReachedTypes([conformance.AbstractType], interner, concrete)
                .Select(conformed => Conformed.Of(context.Graphs.Clones, conformed, concrete, fillers, conformance, conformance.DeclarationNode, interner)));
        }

        var symbols = SymbolCorrespondence.OfMembers(judged.SelectMany(conformed => conformed.Properties
            .Where(answered => answered.Slot.Getter is not null && answered.Answer.Member.Getter is not null)
            .Select(answered => ((object)answered.Slot, (object)answered.Answer.Member))));

        foreach(var conformed in judged)
        {
            Judge(context, concrete, conformed, fillers, symbols, lifted);
        }
    }

    private static void Judge(
        AnalysisContext context, ConcreteType concrete, Conformed conformed,
        List<ConformanceAnalyzer.Filler> fillers, SymbolCorrespondence symbols, LiftedReturns lifted)
    {
        var interner = context.Model.TypeInterner;
        var (closing, abstractType, substitution, mappings, at, properties) = conformed;

        foreach(var slot in abstractType.MethodsList.Where(method => !method.Modifiers.IsStatic))
        {
            if(ConformanceAnswers.Method(context.Graphs.Clones, slot, substitution, fillers, mappings, interner, closing: closing, conformer: concrete) is not { } answer)
            {
                continue;
            }

            var filler = answer.Member;
            var node = mappings is null && filler.DeclaringType == concrete ? filler.DeclarationNode ?? at : at;
            var produced = answer.Source.Apply(filler.ReturnType, interner);
            var promised = answer.Target.Apply(slot.ReturnType, interner);
            var positional = symbols.WithParameters(slot.ParametersList, filler.ParametersList);

            if(ReturnFinding(produced, promised, slot.Modifiers.IsRef || filler.Modifiers.IsRef, lifted.Of(filler), positional) is not null)
            {
                ReportReturn(context, filler.Name, produced, promised, abstractType, node);
            }

            JudgeParameters(context, slot, answer, positional, node);
        }

        foreach(var (slot, answer) in properties)
        {
            var filler = answer.Member;
            var node = mappings is null && filler.DeclaringType == concrete ? filler.DeclarationNode ?? at : at;
            var produced = answer.Source.Apply(filler.Type, interner);
            var promised = answer.Target.Apply(slot.Type, interner);

            if(slot.Getter is not null && filler.Getter is not null
                && ReturnFinding(produced, promised, slot.Modifiers.IsRef || filler.Modifiers.IsRef, lifted.Of(filler), symbols) is not null)
            {
                ReportReturn(context, filler.Name, produced, promised, abstractType, node);
            }

            if(slot.Setter is not null && filler.Setter is not null && SetterFinding(promised, produced, symbols) is not null)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ConstraintStrengthened, node, [],
                    new NameValue(filler.Name), new NameValue("value"),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(promised)), new OptionalValue(SlotKind.Name, null),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(produced)), new OptionalValue(SlotKind.Name, null));
            }
        }
    }

    private static void JudgeParameters(
        AnalysisContext context, Method slot, ConformanceAnswers.MethodAnswer answer, SymbolCorrespondence symbols, SyntaxNode at)
    {
        var filler = answer.Member;
        var interner = context.Model.TypeInterner;

        var promisedParameters = ValuePack.Expand(slot.ParametersList, answer.Target, interner);

        for(var i = 0; i < promisedParameters.Count && i < filler.ParametersList.Count; i++)
        {
            var demandedType = answer.Source.Apply(filler.ParametersList[i].Type, interner);
            var promisedType = promisedParameters[i].Type;

            if(ParameterFinding(promisedType, demandedType, promisedParameters[i].Modifier.IsRef || filler.ParametersList[i].Modifier.IsRef, symbols) is null)
            {
                continue;
            }

            if(promisedParameters[i].Modifier.IsRef || filler.ParametersList[i].Modifier.IsRef)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ConstraintStrengthened, at, [],
                    new NameValue(filler.Name), new NameValue(filler.ParametersList[i].Name),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(promisedType)), new OptionalValue(SlotKind.Name, null),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(demandedType)), new OptionalValue(SlotKind.Name, null));

                continue;
            }

            if(RealRequirement.OfType(demandedType) is { } realDemanded)
            {
                var realPromised = RealRequirement.OfType(promisedType) ?? RealSet.Everything(realDemanded.Kind);

                context.Report(
                    ProgramAnalysisDiagnostics.ConstraintStrengthened, at, [],
                    new NameValue(filler.Name), new NameValue(filler.ParametersList[i].Name),
                    new OptionalValue(SlotKind.Type, null), new OptionalValue(SlotKind.Name, new NameValue(realPromised.ToString())),
                    new OptionalValue(SlotKind.Type, null), new OptionalValue(SlotKind.Name, new NameValue(realDemanded.ToString())));

                continue;
            }

            if(Requirement.OfType(demandedType) is not { } demanded)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ConstraintStrengthened, at, [],
                    new NameValue(filler.Name), new NameValue(filler.ParametersList[i].Name),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(promisedType)), new OptionalValue(SlotKind.Name, null),
                    new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(demandedType)), new OptionalValue(SlotKind.Name, null));

                continue;
            }

            var promised = Requirement.OfType(promisedType) ?? Requirement.Anything;

            context.Report(
                ProgramAnalysisDiagnostics.ConstraintStrengthened, at, [],
                new NameValue(filler.Name), new NameValue(filler.ParametersList[i].Name),
                new OptionalValue(SlotKind.Type, null),
                new OptionalValue(SlotKind.Name, new NameValue(demanded.Bounds.Length > 0 ? RefinementFindings.Describe(promised) : promised.Values.ToString())),
                new OptionalValue(SlotKind.Type, null),
                new OptionalValue(SlotKind.Name, new NameValue(demanded.Bounds.Length > 0 ? RefinementFindings.Describe(demanded) : demanded.Values.ToString())));
        }
    }

    private static void ReportReturn(
        AnalysisContext context, string member, IMistType produced, IMistType promised, AbstractType abstractType, SyntaxNode at)
    {
        context.Report(
            ProgramAnalysisDiagnostics.RefinementReturnUnproven, at, [],
            new NameValue(member), DiagnosticSnapshot.Type(produced), DiagnosticSnapshot.Type(promised), DiagnosticSnapshot.Type(abstractType));
    }

    private sealed record Conformed(
        IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution, ConformanceDeclaration? Mappings, SyntaxNode At,
        IReadOnlyList<(Property Slot, ConformanceAnswers.PropertyAnswer Answer)> Properties)
    {
        public static Conformed Of(CloneDerivation clones,
            (IMistType Type, AbstractType Abstract, TypeSubstitution Substitution) reached, ConcreteType concrete,
            List<ConformanceAnalyzer.Filler> fillers, ConformanceDeclaration? mappings, SyntaxNode at, TypeInterner interner)
        {
            var (closing, abstractType, substitution) = reached;
            var properties = abstractType.PropertiesList
                .Where(property => !property.Modifiers.IsStatic)
                .Select(slot => (Slot: slot, Answer: ConformanceAnswers.Property(clones, slot, substitution, fillers, mappings, interner, concrete, closing)))
                .Where(answered => answered.Answer is not null)
                .Select(answered => (answered.Slot, answered.Answer!))
                .ToList();

            return new Conformed(closing, abstractType, substitution, mappings, at, properties);
        }
    }
}