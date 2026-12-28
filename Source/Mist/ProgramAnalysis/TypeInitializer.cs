using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Inference keys a type's static initialization as one member, including enum values the
/// target stores as static fields. Field reads trigger it; an explicit static constructor
/// also makes other uses triggers, as <see cref="IsPrecise"/> records.
/// </summary>
internal sealed class TypeInitializer
{
    public TypeInitializer(MistType type)
    {
        Type = type;
    }

    public MistType Type { get; }

    public bool IsPrecise => Type is ConcreteType concrete && concrete.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic);

    public bool NotRunBy(Trigger trigger, MistType? scope)
    {
        return trigger.Precise && (!IsPrecise || (ReferenceEquals(Type, scope) && IsOwnInstantiation(trigger.Named)));
    }

    private static bool IsOwnInstantiation(IMistType? named)
    {
        return named is not ConstructedType { Definition: MemberType definition } constructed
            || constructed.TypeArguments.Select((argument, i) => ReferenceEquals(argument, definition.TypeParametersList.ElementAtOrDefault(i))).All(same => same);
    }

    public IEnumerable<object> Initializers()
    {
        if(Type is EnumType enumType)
        {
            foreach(var variant in enumType.MembersList)
            {
                if(variant.Value is { } value)
                {
                    yield return value;
                }
            }

            yield break;
        }

        if(Type is not ConcreteType concrete)
        {
            yield break;
        }

        foreach(var field in concrete.FieldsList)
        {
            if(field is { Modifiers.IsStatic: true, Initializer: { } initializer })
            {
                yield return initializer;
            }
        }

        foreach(var property in concrete.PropertiesList)
        {
            if(property is { Initializer: { } initializer, Modifiers.IsStatic: true })
            {
                yield return initializer;
            }
        }

        foreach(var constructor in concrete.ConstructorsList)
        {
            if(constructor is { Modifiers.IsStatic: true, Body: { } body })
            {
                yield return body;
            }
        }
    }
}

internal readonly record struct Trigger(MistType Type, bool Precise, IMistType? Named, Scope? Member = null);