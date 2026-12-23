using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
        if(constructor is not { ChainedConstructor: { } chained, ChainParameterTypes: { } targets })
        {
            return false;
        }

        IMistType closed(IMistType type)
        {
            var applied = BodyEmitter.Unaliased(closing.Apply(type, interner: null));
            return OptionalUnion.InnerType(applied) ?? applied;
        }

        return constructor.ChainArgumentsList.Zip(targets, chained.ParametersList).Any(passed =>
            TypeParameterReach.Carried(passed.Third.Type).Count > 0
            && closed(passed.Second) is not UnknownType and var target
            && TypeParameterOccurrences.BearsUnknown(target)
            && closed(Operands.Unwrapped(passed.First).Type) is ConstructedType or ITupleType);
    }
}