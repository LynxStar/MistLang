using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The binder clones owned binding and parameter sources when Clone exists; other sources still need
/// judgment here. Every owned slot must contain an owned value in every scope, since the purity judge
/// trusts that invariant when assigning Own provenance (ownership-v2 Requirement 6.9).
/// </summary>
internal static class OwnedDestinations
{
    public static void Judge(AnalysisContext context, SourceRoot root)
    {
        var method = root.Member as Method;
        var origins = new Origins(root.Root, root.Member, ScopeKind.Readonly);

        switch(root.Member)
        {
            case Field field when ReferenceEquals(field.Initializer, root.Root) && OwnedSlots.IsOwned(field, field.DeclaringType):
                Require(context, field.Initializer, $"owned field '{field.Name}'", method, origins);
                break;

            case Property { Initializer: { } initializer, Modifiers: { IsOwned: true, IsStatic: false } } property when ReferenceEquals(initializer, root.Root):
                Require(context, initializer, $"owned property '{property.Name}'", method, origins);
                break;

            case Constructor { ChainedConstructor: { } chained } constructor when root.Root is Expression argument:
                var index = constructor.ChainArgumentsList.IndexOf(argument);

                if(index >= 0 && index < chained.ParametersList.Count && IsOwned(chained.ParametersList[index]))
                {
                    Require(context, argument, $"owned parameter '{chained.ParametersList[index].Name}'", method, origins);
                }

                break;
        }

        Visit(context, root.Root, method, origins, storesJudgedByPurity: Promised(root));
    }

    private static void Visit(AnalysisContext context, object node, Method? method, Origins origins, bool storesJudgedByPurity)
    {
        switch(node)
        {
            case LocalDeclarationStatement { Local: { Ownership: OwnershipKind.Owned } local, Initializer: { } value }:
                Require(context, value, $"owned binding '{local.Name}'", method, origins, extracts: true);
                break;

            case AssignmentExpression or SwapExpression or ReplaceExpression:
                foreach(var (target, value) in node is AssignmentExpression assignment ? Deconstructions.Pairs(assignment) : Exchanges.Stores(node))
                {
                    if(target is LocalReferenceExpression { Local: { Ownership: OwnershipKind.Owned } local })
                    {
                        Require(context, value, $"owned binding '{local.Name}'", method, origins, extracts: true);
                    }
                    else if(!storesJudgedByPurity && Destination(target, origins) is { } destination)
                    {
                        Require(context, value, destination, method, origins);
                    }
                }

                break;

            case CompoundAssignmentExpression { Target: LocalReferenceExpression { Local: { Ownership: OwnershipKind.Owned } local } } compound:
                Require(context, compound, $"owned binding '{local.Name}'", method, origins, extracts: true);
                break;

            case CompoundAssignmentExpression compound when !storesJudgedByPurity && Destination(compound.Target, origins) is { } destination:
                Require(context, compound, destination, method, origins);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false, Add: null } entry when !storesJudgedByPurity && Destination(entry.Member, holder: null) is { } destination:
                Require(context, entry.Value, destination, method, origins);
                break;

            case CloneExpression { CopiesOwnedFields: true } copy when OwnedStructCopies.Of(copy.Type, context.Model.Clones).Refusal is { } refusal:
                var reason = CloneDerivation.Describe(copy.Type, refusal);
                if(!refusal.Remedied)
                {
                    reason += "; give that field's type a 'Clone()' of its own or move from an owned source";
                }

                context.Report(ProgramAnalysisDiagnostics.NotClonable, copy.Node, [copy], DiagnosticSnapshot.Type(copy.Type), new NameValue(reason));
                break;

            case InvocationExpression invocation:
                Arguments(context, invocation.Arguments, invocation.Parameters, method, origins);
                RequireDerivable(context, invocation);
                break;

            case NewExpression allocation:
                Arguments(context, allocation.Arguments, allocation.Constructor?.ParametersList, method, origins);
                break;

            case CastExpression { Operator: CastOperator { CopiesDerivedClone: true } } cast:
                RequireDerivable(context, cast, context.Model.Clones.Judge(cast.Operand.Type).Kind == CloneKind.Refused ? cast.Operand.Type : cast.TargetType);
                break;
        }

        var nested = storesJudgedByPurity && node is not (LambdaExpression or LocalFunctionStatement);

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            Visit(context, child, method, origins, nested);
        }
    }

    private static bool Promised(SourceRoot root)
    {
        var modifiers = root.Member switch
        {
            Method member when ReferenceEquals(member.Body, root.Root) => member.Modifiers,
            Property property => PurityInference.AccessorOf(property.Getter, property.Setter, root.Root) is { } accessor ? accessor.OwnModifiers ?? property.Modifiers : null,
            Indexer indexer => PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root.Root) is { } accessor ? accessor.OwnModifiers ?? indexer.Modifiers : null,
            _ => (MemberModifiers?)null,
        };

        return modifiers is { IsPure: true } or { IsLocal: true };
    }

    public static void JudgeDefaults(AnalysisContext context, ConcreteType type)
    {
        if(type.DefaultBlock is { } block)
        {
            JudgeEntries(context, block.Entries, type);
        }
    }

    private static void JudgeEntries(AnalysisContext context, IReadOnlyList<DefaultEntry> entries, MemberType? holder)
    {
        foreach(var entry in entries)
        {
            var field = (holder as ConcreteType)?.FieldsList.Find(candidate => candidate.Name == entry.FieldName && !candidate.Modifiers.IsStatic);

            switch(entry)
            {
                case DefaultValueEntry valued when field is not null && OwnedSlots.IsOwned(field, holder):
                    Require(context, valued.Value, $"owned field '{field.Name}'", null, new Origins(valued.Value, null, ScopeKind.Readonly));
                    break;

                case DefaultBindingEntry binding:
                    JudgeEntries(context, binding.NestedEntries, PurityJudge.DefinitionOf(binding.BoundType ?? field?.Type ?? UnknownType.Instance) as MemberType);
                    break;
            }
        }
    }

    private static void Arguments(
        AnalysisContext context, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? method, Origins origins)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(IsOwned(parameters[i]))
            {
                Require(context, arguments[i], $"owned parameter '{parameters[i].Name}'", method, origins);
            }
        }
    }

    private static bool IsOwned(Parameter parameter)
    {
        return parameter.Modifier.Ownership == OwnershipKind.Owned && !parameter.IsFlattened;
    }

    private static string? Destination(Expression target, Origins origins)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } when OwnedSlots.IsOwned(field, field.DeclaringType) => $"owned field '{field.Name}'",
            BackingFieldReferenceExpression { Property: { Modifiers: { IsOwned: true, IsStatic: false } } backed } => $"owned property '{backed.Name}'",
            MemberAccessExpression { Member: var member, Receiver: var receiver } => Destination(member, receiver.Type),
            PropertyReferenceExpression { Property: { Modifiers: { IsOwned: true, IsStatic: false } } property } => $"owned property '{property.Name}'",
            LocalReferenceExpression { Local: { IsRef: true } local } when origins.ReferentOf(local) is { } referent && IsOwningSlot(referent, origins) => $"the owned slot '{local.Name}' refers to",
            InvocationExpression { Signature: { Modifiers.IsRef: true } called } => $"the slot '{called.Name}' returns a reference to",
            _ => null,
        };
    }

    private static bool IsOwningSlot(Expression referent, Origins origins)
    {
        return Unwrapped(referent) switch
        {
            FieldReferenceExpression { Field: var field } => OwnedSlots.IsOwned(field, field.DeclaringType),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } => OwnedSlots.IsOwned(field, receiver.Type),
            LocalReferenceExpression { Local: { IsRef: true } local } => origins.ReferentOf(local) is { } inner && IsOwningSlot(inner, origins),
            _ => origins.IsOwnedSlot(referent),
        };
    }

    private static string? Destination(LookupResult? member, IMistType? holder)
    {
        return member switch
        {
            FieldResult { Field: var field } when OwnedSlots.IsOwned(field, holder) => $"owned field '{field.Name}'",
            PropertyResult { Property: { Modifiers: { IsOwned: true, IsStatic: false } } property } => $"owned property '{property.Name}'",
            _ => null,
        };
    }

    private static void Require(AnalysisContext context, Expression value, string destination, Method? method, Origins origins, bool extracts = false)
    {
        var locals = LocalOwnership.For(context.RootOf(value) ?? value);
        var localSource = Unwrapped(value) as LocalReferenceExpression;
        if((localSource is { Local.InfersOwnership: true } inferred && locals.Of(inferred.Local) < ThisTier.Owned && NeedsAnOwner(value.Type))
            || (!OwnershipAnalyzer.YieldsOwned(value, method, origins) && !(localSource is { Local.InfersOwnership: true } inferredOwner && locals.Of(inferredOwner.Local) == ThisTier.Owned)))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue(OwnershipAnalyzer.Unowned(value) + WhyNotCloned(context, value.Type)));
        }
        else if(!extracts && !OwnedTypes.IsCopyable(value.Type, context.Model.Clones) && OwnershipAnalyzer.HeldInSlot(value, method) is { } field
            && Place.Of(Unwrapped(value)) is not { IsRoot: false })
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue($"owned field '{field}' still holds it, and only an owned binding may take a value out of one"));
        }
        else if(Unwrapped(value) is LocalReferenceExpression { Local: var local } && !OwnershipAnalyzer.Tracked(local) && !(local.InfersOwnership && locals.Of(local) == ThisTier.Owned)
            && OwnershipFlow.Changeable(local.Type))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue($"local '{local.Name}' is not an owned binding, so nothing stops it being used after the move"));
        }
    }

    private static bool NeedsAnOwner(IMistType type)
    {
        return (!Origins.IsUnchangeable(type) && !ThisTiers.IsValue(type)) || OwnedSlots.IsOwnedValue(type);
    }

    private static void RequireDerivable(AnalysisContext context, InvocationExpression invocation)
    {
        if((invocation.Method?.SourceDeclaration ?? invocation.Method) is { IsDerivedClone: true }
            && invocation.Receiver is MemberAccessExpression { Receiver: { } receiver })
        {
            RequireDerivable(context, invocation, receiver.Type);
        }
    }

    private static void RequireDerivable(AnalysisContext context, Expression copying, IMistType type)
    {
        if(context.Model.Clones.Judge(type).Refusal is { } refusal)
        {
            context.Report(
                ProgramAnalysisDiagnostics.NotClonable, copying.Node, [copying],
                DiagnosticSnapshot.Type(type), new NameValue(CloneDerivation.Describe(type, refusal)));
        }
    }

    private static string WhyNotCloned(AnalysisContext context, IMistType type)
    {
        return CloneDerivation.IsInMist((type is ConstructedType constructed ? constructed.Definition : type) as MistType)
            && context.Model.Clones.Judge(type).Refusal is { } refusal
                ? $"; {CloneDerivation.Describe(type, refusal)}"
                : "";
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
            CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
            AsExpression converted => Unwrapped(converted.Operand),
            _ => expression,
        };
    }
}