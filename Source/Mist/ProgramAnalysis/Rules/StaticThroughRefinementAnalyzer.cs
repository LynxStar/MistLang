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
            var (member, receiver, name) = node switch
            {
                InvocationExpression { Method: { Modifiers.IsStatic: true } method } invocation => (method, Receiver(invocation.Receiver), method.Name),
                FunctionReferenceExpression { Method: { Modifiers.IsStatic: true } method } reference => (method, reference.Receiver, method.Name),
                MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: true, HasBackingStorage: false } property } } access
                    => ((object)property, access.Receiver, property.Name),
                _ => (null, null, null),
            };

            if(member is null || receiver is not TypeReferenceExpression { ReferencedType: var closing } || Unnamed(closing) is not [var first, ..] unnamed)
            {
                continue;
            }

            if(StaticThroughRefinement.Judge(member, unnamed) is { } use)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.StaticThroughRefinement, ((Expression)node).Node, [(Expression)node],
                    new NameValue(name!), DiagnosticSnapshot.Type(closing), new NameValue(first.Name), new EnumValue(use.Uses), new NameValue(use.What),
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

    private static List<TypeParameter> Unnamed(IMistType closing)
    {
        var unnamed = new List<TypeParameter>();
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        for(var current = Ancestry.Unwrap(closing) as ConstructedType; current is not null; current = current.Enclosing)
        {
            unnamed.AddRange(Unnamed(current, seen));
        }

        return unnamed;
    }

    private static IEnumerable<TypeParameter> Unnamed(ConstructedType closing, HashSet<IMistType> seen)
    {
        if(!seen.Add(closing.Definition) || closing.Definition is not IHasTypeParameters definition)
        {
            return [];
        }

        var own = definition.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }
            && parameter.Ordinal < closing.TypeArguments.Count && closing.TypeArguments[parameter.Ordinal] is RefinementArgument).ToList();
        if(own.Count == 0 || closing.Definition is not MistType declaration)
        {
            return own;
        }

        var substitution = TypeSubstitution.ForReceiver(closing);
        return own.Concat(Ancestry.BasesOf(declaration).Select(inherited => substitution.Apply(inherited, interner: null)).OfType<ConstructedType>()
            .SelectMany(inherited => Unnamed(inherited, seen)));
    }
}