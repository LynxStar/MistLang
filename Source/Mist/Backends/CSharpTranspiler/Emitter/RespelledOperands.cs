using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An operand C# would find the selected operator through a second time. C# looks for an operator in the type of each
/// operand, and it counts one declaration reached through two spellings of one construction, which differ only in
/// tuple element names, as two candidates that tie. Mist holds the two spellings to be one type
/// (assembly-type-provider Requirement 7.7), so the operand is converted to the parameter as the selected operator
/// spells it, which is an identity conversion.
/// </summary>
internal static class RespelledOperands
{
    public static string? Conversion(IMistType operand, int position, Operator declared, IReadOnlyList<IMistType>? closed)
    {
        if(closed is null || closed.Count < 2 || Reached(Present(operand), declared) is not { } reached)
        {
            return null;
        }

        var spelled = TypeNameEmitter.Emit(reached);

        return closed.Select(Present).Any(parameter => ConversionRelation.IsIdentity(parameter, reached) && TypeNameEmitter.Emit(parameter) != spelled)
            ? TypeNameEmitter.Emit(closed[position])
            : null;
    }

    private static ConstructedType? Reached(IMistType operand, Operator declared)
    {
        for(var type = operand; type is ConstructedType or ConcreteType; type = ConversionRelation.Bases(type).FirstOrDefault())
        {
            if(type is ConstructedType constructed && ReferenceEquals(constructed.Definition, declared.DeclaringType))
            {
                return constructed;
            }
        }

        return null;
    }

    private static IMistType Present(IMistType type)
    {
        var written = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));

        return OptionalUnion.InnerType(written) is { } inner ? BodyEmitter.Unaliased(inner) : written;
    }
}