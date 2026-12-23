using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class StaticThroughRefinementAnalyzer : IProgramAnalyzer
{
    public string Id => "static-through-refinement";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            var (member, owner, receiver, name) = node switch
            {
                InvocationExpression { Method: { Modifiers.IsStatic: true } method } invocation => (method, method.DeclaringType, Receiver(invocation.Receiver), method.Name),
                FunctionReferenceExpression { Method: { Modifiers.IsStatic: true } method } reference => (method, method.DeclaringType, reference.Receiver, method.Name),
                MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: true, HasBackingStorage: false } property } } access
                    => ((object)property, property.DeclaringType, access.Receiver, property.Name),
                _ => (null, null, null, null),
            };

            if(member is null || receiver is not TypeReferenceExpression { ReferencedType: var closing })
            {
                continue;
            }

            var refined = RefinementClosings.Slot(closing)?.Parameter;
            List<TypeParameter> unnamed = [.. Unknown(closing, owner), .. refined is null ? [] : Refined(closing, owner)];
            if(unnamed is not [var first, ..])
            {
                continue;
            }

            if(StaticThroughRefinement.Judge(member, unnamed) is { } use)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.StaticThroughRefinement, ((Expression)node).Node, [(Expression)node],
                    new NameValue(name!), DiagnosticSnapshot.Type(closing), new NameValue((refined ?? first).Name), new EnumValue(use.Uses), new NameValue(use.What),
                    new OptionalValue(SlotKind.Name, use.Through is { } through ? new NameValue($" in '{through}'") : null));
            }
        }
    }

    private static Expression? Receiver(Expression callee)
    {
        return callee switch
        {
            MethodGroupExpression group => group.Receiver,
            MemberAccessExpression access => access.Receiver,
            _ => null,
        };
    }

    private static List<TypeParameter> Refined(IMistType closing, MemberType? owner)
    {
        var written = Ancestry.Unwrap(closing) as ConstructedType;
        var reached = new HashSet<(MistType Declaration, TypeParameter Slot)>();

        if(owner is not null && Ancestry.SubstitutionTo(closing, owner, interner: null) is { } substitution)
        {
            Reach(owner, substitution, reached);
        }
        else if(written?.Definition is MistType definition)
        {
            Reach(definition, TypeSubstitution.ForReceiver(written), reached);
        }

        return [.. reached.Select(slot => slot.Slot).Distinct()];
    }

    private static void Reach(MistType declaration, TypeSubstitution substitution, HashSet<(MistType Declaration, TypeParameter Slot)> reached)
    {
        var added = StaticThroughRefinement.SlotsInScope(declaration)
            .Where(slot => substitution.Apply(slot, interner: null) is RefinementArgument && reached.Add((declaration, slot))).ToList();
        if(added.Count == 0)
        {
            return;
        }

        foreach(var inherited in Ancestry.BasesOf(declaration))
        {
            var closed = substitution.Apply(inherited, interner: null);
            var construction = closed as ConstructedType;
            if((construction?.Definition ?? closed) is MistType definition)
            {
                Reach(definition, substitution.Extend(TypeSubstitution.ForReceiver(construction)), reached);
            }
        }

        if(declaration.DeclaringType is { } enclosing)
        {
            Reach(enclosing, substitution, reached);
        }
    }

    private static List<TypeParameter> Unknown(IMistType closing, MemberType? declaring)
    {
        return declaring is not null
            && Ancestry.Unwrap(closing) is ConstructedType { Definition: MistType held } constructed
            && Ancestry.PathTo(held, declaring) is { } path
            ? [.. RefinementClosings.UnknownSlots(declaring, TypeSubstitution.ForPath(constructed, path, interner: null))]
            : [];
    }
}