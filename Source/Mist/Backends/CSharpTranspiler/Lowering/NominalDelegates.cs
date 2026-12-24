using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where C# has no conversion from a delegate a caller spells <c>dynamic</c> to the one a generic emitted once declares. A
/// delegate that takes <c>dynamic</c> can be handed a class of the closing, but one that answers <c>dynamic</c> answers no
/// closing. A null declared type is a slot the generic's own parameter fills whole.
/// </summary>
internal static class NominalDelegates
{
    public static bool Lacks(IMistType? declared, IMistType closed, IMistType given, bool convertsTuples = true)
    {
        return Lacks(declared, closed, given, answers: true, isWithin: !convertsTuples, toNominal: true);
    }

    public static bool Carries(IMistType declared, IMistType closed, Expression argument)
    {
        return !Lacks(declared, closed, closed, answers: true, isWithin: false, toNominal: false) && !Refuses(argument, closed);
    }

    public static IMistType Handed(FunctionReferenceExpression group)
    {
        if(group is { Receiver: { } view, Method.Modifiers.IsStatic: false } && DynamicOperands.Spells(view.Type))
        {
            return group.Type;
        }

        var named = group.Receiver?.Type is ConstructedType receiver && ReferenceEquals(receiver.Definition, group.Method.DeclaringType) ? receiver : null;
        var closing = TypeSubstitution.ForReceiver(named).Extend(TypeSubstitution.ForMethod(group.Method, group.TypeArguments));
        return new FunctionType([.. group.Method.ParametersList.Select(parameter => closing.Apply(parameter.Type, interner: null))], closing.Apply(group.Method.ReturnType, interner: null));
    }

    private static bool Refuses(Expression argument, IMistType closed)
    {
        return (argument, UnionSpecialization.Present(closed)) switch
        {
            (TupleLiteralExpression literal, ITupleType tuple) => literal.Elements.Zip(tuple.ElementTypes).Any(element => Refuses(element.First, element.Second)),
            (FunctionReferenceExpression group, var taken) => Lacks(null, taken, group.Method.DeclaringType is { } owner && UnionSpecialization.Specializes(owner) ? group.Type : Handed(group)),
            (LambdaExpression { Type: IFunctionType given } lambda, IFunctionType taken) => AnyLacks(null, taken.ParameterTypes, given.ParameterTypes, answers: false, isWithin: true, toNominal: true)
                || (DynamicOperands.Respells(taken.ReturnType) && UnionSpecialization.Results(lambda).Any(result => !DynamicOperands.Spells(taken.ReturnType)
                    || (!taken.ParameterTypes.Any(DynamicOperands.Respells) && IsAnother(result, taken.ReturnType)))),
            _ => false,
        };
    }

    private static bool IsAnother(Expression result, IMistType closing)
    {
        var selected = Operands.Selected(result).ToList();
        return !selected.Exists(DynamicOperands.Is) && selected.Exists(each => UnionSpecialization.IsView(each.Type, closing));
    }

    private static bool Lacks(IMistType? declared, IMistType closed, IMistType given, bool? answers, bool isWithin, bool toNominal)
    {
        if(toNominal && declared is not null && !DynamicOperands.NamesOwner(declared))
        {
            return false;
        }

        var written = declared is null ? null : UnionSpecialization.Present(declared);
        var (taken, held) = (UnionSpecialization.Present(closed), UnionSpecialization.Present(given));
        return (taken, held) switch
        {
            (IFunctionType to, IFunctionType from) => Lacks((written as IFunctionType)?.ReturnType, to.ReturnType, from.ReturnType, answers, isWithin: true, toNominal)
                || AnyLacks((written as IFunctionType)?.ParameterTypes, to.ParameterTypes, from.ParameterTypes, !answers, isWithin: true, toNominal),
            (ITupleType to, ITupleType from) => AnyLacks((written as ITupleType)?.ElementTypes, to.ElementTypes, from.ElementTypes, isWithin ? null : answers, isWithin, toNominal),
            _ when toNominal => (answers != false || TypeNameEmitter.IsValueKind(taken)) && DynamicOperands.Respells(held) && (written is null ? DynamicOperands.Respells(taken) : DynamicOperands.Respells(written, taken)),
            _ => written is not null && DynamicOperands.Respells(taken) && !DynamicOperands.Respells(written, taken) && (answers != true || !IsReference(taken)),
        };
    }

    private static bool AnyLacks(IReadOnlyList<IMistType>? declared, IReadOnlyList<IMistType> closed, IReadOnlyList<IMistType> given, bool? answers, bool isWithin, bool toNominal)
    {
        return closed.Zip(given).Index().Any(each => Lacks(declared?.Count == closed.Count ? declared[each.Index] : null, each.Item.First, each.Item.Second, answers, isWithin, toNominal));
    }

    private static bool IsReference(IMistType type)
    {
        return Indexability.ArrayElement(type) is { } element ? IsReference(UnionSpecialization.Present(element)) : DynamicOperands.Spells(type) && !TypeNameEmitter.IsValueKind(type);
    }
}