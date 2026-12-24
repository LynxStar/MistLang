using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private bool AddRespelled(ProgramModelClass model, HashSet<MemberType> respelled)
    {
        var before = respelled.Count;
        var deriving = model.TypesByFQN.Values.OfType<ConcreteType>()
            .Where(type => type is { OwesDeclarations: false, BaseType: not null, Assembly.Kind: not MistAssemblyKind.Ambient } && !types.ContainsKey(type));
        respelled.UnionWith(deriving.SelectMany(RespelledAnswers.Abstracts).Where(type => !types.ContainsKey(type)));

        foreach(var instance in types.Values.SelectMany(instances => instances).Where(TypeParameterOccurrences.BearsUnknown))
        {
            using var copy = TypeEmitter.Specializing(instance);
            respelled.UnionWith(RespelledAnswers.Abstracts(instance).Where(type => !types.ContainsKey(type)));
        }

        return respelled.Count > before;
    }

    /// <summary>
    /// A base closed with <c>unknown</c> whose constructor is handed a view of another closing. One C# generic takes the
    /// nominal closing there, which no such object is, while a copy for that closing takes <c>dynamic</c>. C# converts a
    /// <c>dynamic</c> element of a tuple literal and the <c>dynamic</c> result of a lambda at run time, so such a value asks
    /// only through <paramref name="views"/>.
    /// </summary>
    private static MemberType? BaseTakingView(IMistType derived, TypeSubstitution closing, ConvertedViews? views = null)
    {
        using var closed = TypeNameEmitter.Substituting(closing);

        return derived is ClassType { BaseType: { } written } type
            && BodyEmitter.Unaliased(closing.Apply(written, interner: null)) is ConstructedType { Definition: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } declared } reached
            && TypeParameterOccurrences.BearsUnknown(reached)
            && type.ConstructorsList.Exists(constructor => constructor.ChainKind == ConstructorChainKind.Base && HandsView(constructor, closing, views))
                ? declared
                : null;
    }

    private static bool HandsView(Constructor constructor, TypeSubstitution closing, ConvertedViews? views)
    {
        return constructor is { ChainedConstructor.ParametersList: { } parameters, ChainParameterTypes: { } targets }
            && HandsView(constructor.ChainArgumentsList, parameters, targets, closing, views);
    }

    private static bool HandsView(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType> targets, TypeSubstitution closing, ConvertedViews? views)
    {
        var collected = BodyEmitter.Collected(arguments, parameters, targets);

        return arguments.Index().Any(passed =>
        {
            var (index, target) = collected is var (slot, element) && passed.Index >= slot ? (slot, element)
                : (passed.Index, passed.Index < targets.Count ? targets[passed.Index] : null);

            return target is not null && TypeParameterReach.Carried(parameters[index].Type).Count > 0 && HandsView(passed.Item, target, closing, views);
        });
    }

    private static bool HandsView(Expression argument, IMistType target, TypeSubstitution closing, ConvertedViews? views)
    {
        var taken = Present(closing.Apply(target, interner: null));

        return Operands.Selected(argument).Any(value => value switch
        {
            TupleLiteralExpression literal when taken is ITupleType tuple && literal.Elements.Count == tuple.ElementTypes.Count
                => literal.Elements.Zip(tuple.ElementTypes).Any(element => (views is not null || !DynamicOperands.Is(element.First))
                    && HandsView(element.First, element.Second, closing, views)),
            LambdaExpression lambda when views is not null && taken is IFunctionType function => Results(lambda).Any(result => HandsView(result, function.ReturnType, closing, views)),
            LambdaExpression => false,
            FunctionReferenceExpression { Receiver: { } view, Method.Modifiers.IsStatic: false } when DynamicOperands.Spells(view.Type) => AnswersView(taken),
            FunctionReferenceExpression group => AnswersView(group.Method.ReturnType) || group.Method.ParametersList.Exists(parameter => AnswersView(parameter.Type, isAnswer: false)),
            ArrayLiteralExpression => DynamicOperands.Respells(taken),
            _ when taken is IFunctionType => !DynamicOperands.Is(value) && AnswersView(taken),
            _ => IsView(closing.Apply(value.Type, interner: null), taken, views),
        });
    }

    private static IEnumerable<Expression> Results(LambdaExpression lambda)
    {
        return lambda.Result is { } result ? [result] : lambda.Body is { } body ? BodyWalker.Returned(body, byReference: false) : [];
    }

    /// <summary>
    /// Whether C# has no conversion from a delegate spelled <c>dynamic</c> to the one spelled with the nominal closing. It lets a
    /// delegate that takes <c>dynamic</c> be handed the closing, but one that answers <c>dynamic</c> answers no closing.
    /// </summary>
    private static bool AnswersView(IMistType type, bool isAnswer = true)
    {
        return Present(type) switch
        {
            IFunctionType function => AnswersView(function.ReturnType, isAnswer) || function.ParameterTypes.Any(parameter => AnswersView(parameter, !isAnswer)),
            ITupleType tuple => tuple.ElementTypes.Any(DynamicOperands.Respells),
            var other => isAnswer && DynamicOperands.Respells(other),
        };
    }

    private static bool IsView(IMistType held, IMistType target, ConvertedViews? views)
    {
        return (Present(held), Present(target)) switch
        {
            (ITupleType given, ITupleType taken) => given.ElementTypes.Zip(taken.ElementTypes).Any(element => IsView(element.First, element.Second, views)),
            (var given, ConstructedType { Definition: MemberType declared } taken) when DynamicOperands.Respells(taken)
                => (given is ConstructedType && TypeParameterOccurrences.BearsUnknown(given) && views?.HoldsAnother(taken) != false)
                    || (DeclaringConstruction(given, declared) is { } reached && !ConversionRelation.IsIdentity(reached, taken)),
            _ => false,
        };
    }

    private static IMistType Present(IMistType type)
    {
        var unaliased = BodyEmitter.Unaliased(type);
        return OptionalUnion.InnerType(unaliased) is { } present ? BodyEmitter.Unaliased(present) : unaliased;
    }
}