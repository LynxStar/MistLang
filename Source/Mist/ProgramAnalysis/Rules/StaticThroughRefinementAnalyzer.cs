using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

            if(member is null || receiver is not TypeReferenceExpression { ReferencedType: var closing } || Unnamed(closing, member) is not [var first, ..] unnamed)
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

    private static List<TypeParameter> Unnamed(IMistType closing, object member)
    {
        var unnamed = Unknown(closing, (member as Method)?.DeclaringType ?? (member as Property)?.DeclaringType);

        for(var current = Ancestry.Unwrap(closing) as ConstructedType; current is not null; current = current.Enclosing)
        {
            if(current.Definition is IHasTypeParameters definition)
            {
                unnamed.AddRange(definition.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }
                    && parameter.Ordinal < current.TypeArguments.Count && current.TypeArguments[parameter.Ordinal] is RefinementArgument));
            }
        }

        return unnamed;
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