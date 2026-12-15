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

    public AbstractArgumentValues(IReadOnlyList<object> nodes)
    {
        foreach(var node in nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Local: { IsRef: true } or { Ownership: OwnershipKind.Borrowed }, Initializer: { } aliased }:
                    Expose(aliased);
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
        if(Assignability.RequiresUnknownView(value.Type, target))
        {
            return false;
        }

        if(!AbstractCallTypes.IsConstructedView(value.Type))
        {
            return ConversionRelation.IsWithinAsItself(ConversionRelation.Unrefined(value.Type), ConversionRelation.Unrefined(target));
        }

        if(value is not LocalReferenceExpression { Local: { IsRef: false, Parameter: null, Ownership: not OwnershipKind.Borrowed } local })
        {
            return value is InvocationExpression call && HasExactReturn(call);
        }

        if(exposed.Contains(local) || !sources.TryGetValue(local, out var values) || !checking.Add(local))
        {
            return false;
        }

        var exact = values.TrueForAll(source => ProvesExact(source, target, checking));
        _ = checking.Remove(local);
        return exact;
    }

    private static bool HasExactReturn(InvocationExpression call)
    {
        var declaration = call.Method?.SourceDeclaration ?? call.Method;
        if(declaration is null || TypeParameterOccurrences.BearsUnknown(declaration.ReturnType)
            || (Operands.ReceiverOf(call) is { } receiver && AbstractCallTypes.IsConstructedView(receiver.Type)))
        {
            return false;
        }

        var arguments = call.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            FunctionReferenceExpression function => function.TypeArguments,
            _ => [],
        };

        return arguments.Count == declaration.TypeParametersList.Count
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