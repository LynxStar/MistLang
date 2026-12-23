using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// A base closed with <c>unknown</c> whose constructor is handed a view of another closing. One C# generic takes the
    /// nominal closing there, which no such object is, while a copy for that closing takes <c>dynamic</c>.
    /// </summary>
    private static MemberType? BaseTakingView(IMistType derived, TypeSubstitution closing)
    {
        return derived is ClassType { BaseType: { } written } type
            && BodyEmitter.Unaliased(closing.Apply(written, interner: null)) is ConstructedType { Definition: ClassType { Assembly.Kind: not MistAssemblyKind.Ambient } declared } reached
            && TypeParameterOccurrences.BearsUnknown(reached)
            && type.ConstructorsList.Exists(constructor => constructor.ChainKind == ConstructorChainKind.Base && HandsView(constructor, closing))
                ? declared
                : null;
    }

    private static bool HandsView(Constructor constructor, TypeSubstitution closing)
    {
        return constructor is { ChainedConstructor: { } chained, ChainParameterTypes: { } targets }
            && constructor.ChainArgumentsList.Zip(targets, chained.ParametersList).Any(passed =>
                TypeParameterReach.Carried(passed.Third.Type).Count > 0 && HandsView(passed.First, passed.Second, closing));
    }

    private static bool HandsView(Expression argument, IMistType target, TypeSubstitution closing)
    {
        var taken = Present(closing.Apply(target, interner: null));

        return Operands.Selected(argument).Any(value => value switch
        {
            TupleLiteralExpression literal when taken is ITupleType tuple && literal.Elements.Count == tuple.ElementTypes.Count
                => literal.Elements.Zip(tuple.ElementTypes).Any(element => HandsView(element.First, element.Second, closing)),
            ArrayLiteralExpression => false,
            _ => IsView(closing.Apply(value.Type, interner: null), taken),
        });
    }

    private static bool IsView(IMistType held, IMistType target)
    {
        return (Present(held), Present(target)) switch
        {
            (ITupleType given, ITupleType taken) => given.ElementTypes.Zip(taken.ElementTypes).Any(element => IsView(element.First, element.Second)),
            (var given, ConstructedType { Definition: MemberType declared } taken) when TypeParameterOccurrences.BearsUnknown(taken)
                => (given is ConstructedType && TypeParameterOccurrences.BearsUnknown(given))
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