using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Static CLR abstract members are projected rather than declared in Mist and fill no slot
/// (abstract-type-unification Requirement 14.8); declaration placement checks exclude them.
/// </summary>
internal sealed class DeclarationPlacementAnalyzer : IProgramAnalyzer
{
    public string Id => "declaration-shape-checks";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types)
        {
            if(type is AbstractType abstractType)
            {
                foreach(var member in StaticMembers(abstractType))
                {
                    Report(context, member.Declaration, DeclarationModifierDiagnostics.StaticOnAbstractMember,
                        new EnumValue(member.Kind), new NameValue(member.Name), DiagnosticSnapshot.Type(abstractType));
                }
            }

            if(type is ConcreteType { CloneSource: null } concrete)
            {
                foreach(var callable in concrete.OperatorsList.Concat<Method>(concrete.CastOperatorsList))
                {
                    foreach(var parameter in RefParameters(callable))
                    {
                        var refusal = parameter.Modifier.IsReadonly
                            ? DeclarationModifierDiagnostics.ReadonlyRefOnOperatorParameter
                            : DeclarationModifierDiagnostics.RefOnOperatorParameter;
                        Report(context, parameter.DeclarationNode, refusal, new NameValue(parameter.Name), new NameValue(Describe(callable)));
                    }
                }
            }
        }

        foreach(var parameter in DeclaredParameters(context))
        {
            if(WrittenOrderRefusal(parameter) is { } refusal)
            {
                Report(context, parameter.DeclarationNode, refusal.Descriptor, new NameValue(parameter.Name), new TextValue(refusal.Remedy));
            }
        }
    }

    public static (MistDiagnostic Descriptor, string Remedy)? WrittenOrderRefusal(Parameter parameter)
    {
        return parameter switch
        {
            { RefPrecedesOwnership: true, Modifier.Ownership: OwnershipKind.Borrowed } => (DeclarationModifierDiagnostics.SlotBorrowWrittenRefFirst,
                "Write 'borrowed ref' to lend the location, or 'borrowed' to lend the object alone."),
            { Modifier: { IsReadonly: true, IsRef: true, Ownership: OwnershipKind.Borrowed } } => (DeclarationModifierDiagnostics.ReadonlySlotBorrow,
                "Write 'borrowed ref' for a callee that may write the location, 'borrowed' to lend the object alone, or 'readonly ref' for a read-only view."),
            { Modifier: { IsRef: true, Ownership: OwnershipKind.Owned } } => (DeclarationModifierDiagnostics.RefWithOwned,
                "Write 'owned' for a callee that takes the value, or 'borrowed ref' for one that may leave a different value in the caller's location."),
            _ => null,
        };
    }

    public static IEnumerable<Parameter> DeclaredParameters(AnalysisContext context)
    {
        var members = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null }).ToList();
        var callables = members.SelectMany(type => type.EnumerateDelegates())
            .Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function));

        return callables.SelectMany(callable => callable.ParametersList)
            .Concat(members.SelectMany(type => type.IndexersList).SelectMany(indexer => indexer.ParametersList));
    }

    public static IEnumerable<Parameter> RefParameters(Method callable)
    {
        return callable is Operator or CastOperator
            ? callable.ParametersList.Where(parameter => parameter.Modifier.IsRef)
            : [];
    }

    public static IEnumerable<StaticMember> StaticMembers(AbstractType type)
    {
        if(type.Modifiers.IsClrProjected)
        {
            yield break;
        }

        foreach(var method in type.MethodsList.Where(method => method.Modifiers.IsStatic))
        {
            yield return new StaticMember("method", method.Name, method.DeclarationNode);
        }

        foreach(var property in type.PropertiesList.Where(property => property.Modifiers.IsStatic))
        {
            yield return new StaticMember("property", property.Name, property.DeclarationNode);
        }

        foreach(var indexer in type.IndexersList.Where(indexer => indexer.Modifiers.IsStatic))
        {
            yield return new StaticMember("indexer", "this[]", indexer.DeclarationNode);
        }
    }

    private static string Describe(Method callable)
    {
        return callable is CastOperator cast
            ? $"the {(cast.IsImplicit ? "implicit" : "explicit")} cast operator to '{TypeDisplay.Mist(cast.TargetType)}'"
            : $"operator '{((Operator)callable).Symbol}'";
    }

    private static void Report(AnalysisContext context, SyntaxNode? at, MistDiagnostic descriptor, params SlotValue[] args)
    {
        if(at is not null)
        {
            context.Report(descriptor, at, [], args);
        }
    }

    internal readonly record struct StaticMember(string Kind, string Name, SyntaxNode? Declaration);
}