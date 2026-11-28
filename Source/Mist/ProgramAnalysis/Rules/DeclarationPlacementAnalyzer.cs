using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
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

        var operands = context.Types.OfType<ConcreteType>().SelectMany(type => type.OperatorsList.Concat<Method>(type.CastOperatorsList))
            .SelectMany(callable => callable.ParametersList).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var parameter in DeclaredParameters(context))
        {
            var refusal = parameter switch
            {
                _ when WritesRefBorrowed(parameter) => DeclarationModifierDiagnostics.SlotBorrowWrittenRefFirst,
                _ when operands.Contains(parameter) => null,
                { Modifier: { IsReadonly: true, IsRef: true, Ownership: OwnershipKind.Borrowed } } => DeclarationModifierDiagnostics.ReadonlySlotBorrow,
                { Modifier: { IsRef: true, Ownership: OwnershipKind.Owned } } => DeclarationModifierDiagnostics.RefWithOwned,
                _ => null,
            };

            if(refusal is not null)
            {
                Report(context, parameter.DeclarationNode, refusal, new NameValue(parameter.Name), new TextValue(Remedy(refusal, parameter, context.Model.Clones)));
            }
        }
    }

    internal static string Remedy(MistDiagnostic refusal, Parameter parameter, CloneDerivation clones)
    {
        if(!OwnedTypes.IsOwnedType(parameter.Type, clones))
        {
            var ordinary = $"'{TypeDisplay.Mist(parameter.Type)}' is an ordinary type, so write";
            return ReferenceEquals(refusal, DeclarationModifierDiagnostics.ReadonlySlotBorrow)
                ? $"{ordinary} 'readonly ref' to lend a view of the caller's location, or a bare 'ref' to alias it."
                : $"{ordinary} a bare 'ref' to alias the caller's location, or no keyword to pass the object.";
        }

        return refusal switch
        {
            _ when ReferenceEquals(refusal, DeclarationModifierDiagnostics.ReadonlySlotBorrow) => "Write 'borrowed ref' to lend the location, or 'readonly ref' to lend a view of it.",
            _ when ReferenceEquals(refusal, DeclarationModifierDiagnostics.RefWithOwned) => "Write 'owned' to take the value, or 'borrowed ref' to lend the caller's location.",
            _ => "Write 'borrowed ref' for a callee that may leave a different value in the caller's location, or drop 'ref' to lend the object alone.",
        };
    }

    public static bool WritesRefBorrowed(Parameter parameter)
    {
        return parameter is { RefPrecedesOwnership: true, Modifier.Ownership: OwnershipKind.Borrowed };
    }

    public static IEnumerable<Parameter> DeclaredParameters(AnalysisContext context)
    {
        var members = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null });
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