using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class AbstractArgumentValues
{
    private readonly Dictionary<LocalVariable, List<Expression>> sources = new(ReferenceEqualityComparer.Instance);
    // No local write history can prove what a separately held reference stores.
    private readonly HashSet<LocalVariable> exposed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> declared = new(ReferenceEqualityComparer.Instance);
    private readonly Lazy<StartingValues> starts;

    public AbstractArgumentValues(AnalysisContext context)
    {
        starts = new(() => new StartingValues(context, sources.Keys.Where(local => !declared.Contains(local))));
        foreach(var node in context.Nodes)
        {
            if(node is LocalDeclarationStatement declaration)
            {
                _ = declared.Add(declaration.Local);
            }

            switch(node)
            {
                case LocalDeclarationStatement { Local: { IsRef: true } or { Ownership: OwnershipKind.Borrowed }, Initializer: { } aliased }:
                    Expose(aliased);
                    break;
                case RefRebindStatement { Local: not { IsReadonly: true }, Source: var rebound }:
                    Expose(rebound);
                    break;
                case LocalDeclarationStatement { Local: var local, Initializer: { } initializer }:
                    Add(local, initializer);
                    break;
                case AssignmentExpression { Target: LocalReferenceExpression { Local: var local }, Value: var value }:
                    Add(local, value);
                    break;
                case CompoundAssignmentExpression compound:
                    Expose(compound.Target);
                    break;
                case ReplaceExpression or SwapExpression:
                    foreach(var location in Exchanges.Written(node))
                    {
                        Expose(location);
                    }

                    break;
                case ReturnStatement { IsRef: true, Value: { } location }:
                    Expose(location);
                    break;
                case InvocationExpression call:
                    MarkReferences(call.Arguments, call.Parameters, call.WrittenRef);
                    break;
                case NewExpression creation:
                    MarkReferences(creation.Arguments, creation.Constructor?.ParametersList, creation.WrittenRef);
                    break;
            }
        }
    }

    public bool ProvesExact(Expression? value, IMistType target)
    {
        return value is not null && ProvesExact(value, target, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private bool ProvesExact(Expression value, IMistType target, HashSet<LocalVariable> checking)
    {
        value = Operands.Unwrapped(value);
        if(JudgeType(value.Type, target) is { } settled)
        {
            return settled;
        }

        if(value is not LocalReferenceExpression { Local: { IsRef: false, Parameter: null, Ownership: not OwnershipKind.Borrowed } local } read)
        {
            return value is InvocationExpression call && HasExactReturn(call);
        }

        if(exposed.Contains(local) || !sources.TryGetValue(local, out var values) || !checking.Add(local))
        {
            return false;
        }

        var exact = values.TrueForAll(source => ProvesExact(source, target, checking))
            && (declared.Contains(local) || starts.Value.HeldBy(read) is not { } start || ProvesStart(start, target, checking));
        _ = checking.Remove(local);
        return exact;
    }

    private bool ProvesStart(StartingValue start, IMistType target, HashSet<LocalVariable> checking)
    {
        var source = start.Source is { } written ? Operands.Unwrapped(written) : null;
        var depth = 0;
        while(depth < start.Path.Count && source is TupleLiteralExpression tuple)
        {
            source = Operands.Unwrapped(tuple.Elements[start.Path[depth]]);
            depth++;
        }

        if(source is null || depth == start.Path.Count)
        {
            return source is not null && ProvesExact(source, target, checking);
        }

        var element = start.Path.Skip(depth).Aggregate((IMistType?)source.Type, (type, index) => (type as ITupleType)?.ElementTypes[index]);
        return element is not null && (JudgeType(element, target) ?? (source is InvocationExpression call && HasExactReturn(call)));
    }

    private static bool? JudgeType(IMistType type, IMistType target)
    {
        if(Assignability.RequiresUnknownView(type, target))
        {
            return false;
        }

        return AbstractCallTypes.IsConstructedView(type)
            ? null
            : ConversionRelation.IsWithinAsItself(ConversionRelation.Unrefined(type), ConversionRelation.Unrefined(target));
    }

    public bool ProvesComposite(Expression? value, IMistType declared, IMistType target)
    {
        declared = Ancestry.Unwrap(declared);
        target = Ancestry.Unwrap(target);
        if(OptionalUnion.InnerType(target) is { } inner)
        {
            return (value is not null && Operands.Unwrapped(value) is VoidLiteralExpression { Reading: VoidReading.Absence })
                || ProvesComposite(value, OptionalUnion.InnerType(declared) ?? declared, inner);
        }

        return value is not null && Operands.Unwrapped(value) switch
        {
            InvocationExpression call => HasExactReturn(call),
            FunctionReferenceExpression group => HasExactSignature(group),
            LambdaExpression lambda when target is IFunctionType function
                => ProvesLambdaResult(lambda, (declared as IFunctionType)?.ReturnType ?? declared, function.ReturnType),
            TupleLiteralExpression tuple when target is ITupleType slots
                => ProvesTupleElements(tuple, declared, slots),
            _ => false,
        };
    }

    private bool ProvesLambdaResult(LambdaExpression lambda, IMistType declared, IMistType target)
    {
        if(lambda.Result is { } result)
        {
            return ProvesComponent(result, declared, target);
        }

        return lambda.Body is { } body && BodyWalker.Returns(body).All(statement => statement.Value is not { } returned || ProvesComponent(returned, declared, target));
    }

    private bool ProvesTupleElements(TupleLiteralExpression tuple, IMistType declared, ITupleType target)
    {
        var open = (declared as ITupleType)?.ElementTypes;
        for(var i = 0; i < tuple.Elements.Count && i < target.ElementTypes.Count; i++)
        {
            if(!ProvesComponent(tuple.Elements[i], open?.ElementAtOrDefault(i) ?? declared, target.ElementTypes[i]))
            {
                return false;
            }
        }

        return true;
    }

    private bool ProvesComponent(Expression value, IMistType declared, IMistType target)
    {
        if(AbstractCallTypes.RequiresNominalConstruction(declared, target))
        {
            return ProvesExact(value, target);
        }

        return !AbstractSlotViews.NominalMismatch(declared, value.Type, target) || ProvesComposite(value, declared, target);
    }

    private static bool HasExactSignature(FunctionReferenceExpression group)
    {
        var declaration = group.Method.SourceDeclaration ?? group.Method;
        return HasExactReturn(declaration, group.Receiver, group.TypeArguments)
            && declaration.ParametersList.All(parameter => !TypeParameterOccurrences.BearsUnknown(parameter.Type));
    }

    private static bool HasExactReturn(InvocationExpression call)
    {
        var arguments = call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            FunctionReferenceExpression function => function.TypeArguments,
            _ => [],
        };

        return HasExactReturn(call.Method?.SourceDeclaration ?? call.Method, Operands.ReceiverOf(call), arguments);
    }

    private static bool HasExactReturn(Method? declaration, Expression? receiver, IReadOnlyList<IMistType> arguments)
    {
        return declaration is not null
            && !TypeParameterOccurrences.BearsUnknown(declaration.ReturnType)
            && (receiver is null || !AbstractCallTypes.IsConstructedView(receiver.Type))
            && arguments.Count == declaration.TypeParametersList.Count
            && arguments.All(argument => Ancestry.Unwrap(argument) is UnknownType or ConstructedType { Definition: AbstractType }
                || !TypeParameterOccurrences.BearsUnknown(argument));
    }

    private void Add(LocalVariable local, Expression value)
    {
        if(!sources.TryGetValue(local, out var values))
        {
            values = [];
            sources.Add(local, values);
        }

        values.Add(value);
    }

    private void Expose(Expression location)
    {
        if(Operands.Unwrapped(location) is LocalReferenceExpression { Local: var local })
        {
            _ = exposed.Add(local);
        }
    }

    private void MarkReferences(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<bool> writtenRef)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if((i < writtenRef.Count && writtenRef[i])
                || (parameters is not null && parameters.ElementAtOrDefault(ValuePack.SlotOf(parameters, arguments.Count, i)) is { } parameter && LendingConvention.PassesLocation(parameter)))
            {
                Expose(arguments[i]);
            }
        }
    }
}