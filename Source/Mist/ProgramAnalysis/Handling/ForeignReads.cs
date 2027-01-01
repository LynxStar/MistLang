using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a .NET member may still hold of a value after a parameter that only reads it. The member's list entry vouches for the
/// parameter alone, so the argument's own type has to vouch for the code the read runs: its enumerator, or its text.
/// </summary>
internal sealed class ForeignReads(Changeability changeability)
{
    public ImmutableHashSet<Held> Left(ImmutableHashSet<Held> held, HandedArgument argument)
    {
        return argument.Parameter is Parameter parameter ? Left(held, ReadingOf(parameter), Operands.Unwrapped(argument.Value).Type) : held;
    }

    public ImmutableHashSet<Held> Left(ImmutableHashSet<Held> held, ArgumentReading reading, IMistType type)
    {
        type = CloneDerivation.Underlying(type);

        return reading switch
        {
            ArgumentReading.Elements when Indexability.ArrayElement(type) is { } element => changeability.Narrowed(held, element),
            ArgumentReading.Elements when type is ConstructedType collection && IsReadonly(type, "GetEnumerator")
                => collection.TypeArguments.Aggregate(Held.Nothing, (left, element) => left.Union(changeability.Narrowed(held, element))),
            ArgumentReading.Text when IsReadonly(type, "ToString") => Held.Nothing,
            _ => held,
        };
    }

    private static ArgumentReading ReadingOf(Parameter parameter)
    {
        return parameter is not { IsClrProjected: false, Modifier: { IsReadonly: true, IsRef: false } } ? parameter.Reading
            : parameter.Type is UnknownType ? ArgumentReading.Text
            : ArgumentReading.Elements;
    }

    private static bool IsReadonly(IMistType type, string name)
    {
        return PurityJudge.DefinitionOf(type) is MemberType declaring
            && declaring.MethodsList.Exists(method => method.Name == name && method.ParametersList.Count == 0 && method.Modifiers.IsReadonly && ForeignMembers.Is(method));
    }
}