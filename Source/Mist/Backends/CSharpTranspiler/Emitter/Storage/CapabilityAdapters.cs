using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class CapabilityAdapters
{
    public static CallAdaptation Choose(Method method)
    {
        if(Parsing(method))
        {
            return CallAdaptation.ParseNumber;
        }

        return ArrayMember(method) ? CallAdaptation.ArrayMember : Text(method);
    }

    private static bool Parsing(Method method)
    {
        if(method is not { Name: "Parse", Modifiers.IsStatic: true, DeclaringType: ConcreteType owner }
            || OptionalUnion.InnerType(method.ReturnType)?.FullyQualifiedName != owner.FullyQualifiedName)
        {
            return false;
        }

        var parameters = method.ParametersList.Select(parameter => parameter.Type).ToArray();
        if((owner.CloneSource ?? owner).FullyQualifiedName == "Standard.Int32")
        {
            return parameters switch
            {
                [var text] => OptionalString(text) || (text is ConstructedType span
                    && span.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName
                    && span.TypeArguments[0].FullyQualifiedName == WellKnownTypes.Char.FullyQualifiedName),
                [var text, var provider] => OptionalString(text) && Provider(provider),
                _ => false,
            };
        }

        return (owner.CloneSource ?? owner).FullyQualifiedName is "Standard.UInt64" or "Standard.Single" or "Standard.Double" or "Standard.Decimal"
            && parameters is [var input, var style, var formatProvider]
            && OptionalString(input)
            && style.FullyQualifiedName == "System.Globalization.NumberStyles"
            && Provider(formatProvider);
    }

    private static bool OptionalString(IMistType type)
    {
        return OptionalUnion.InnerType(type)?.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }

    private static bool Provider(IMistType type)
    {
        return OptionalUnion.InnerType(type)?.FullyQualifiedName == "System.IFormatProvider";
    }

    private static bool ArrayMember(Method method)
    {
        if(method.Modifiers.IsStatic
            || method.DeclaringType?.FullyQualifiedName != WellKnownTypes.Array.FullyQualifiedName)
        {
            return false;
        }

        if(method is { Name: "Any", ParametersList.Count: 0 })
        {
            return method.ReturnType.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName;
        }

        if(method.ParametersList is not [var parameter])
        {
            return false;
        }

        var element = method.DeclaringType.TypeParametersList[0];
        return method.Name switch
        {
            "IndexOf" => parameter.Type == element
                && OptionalUnion.InnerType(method.ReturnType)?.FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName,
            "Contains" => parameter.Type == element && method.ReturnType.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName,
            "Sort" => parameter.Type is ConstructedType comparer
                && comparer.Definition.FullyQualifiedName == "System.Collections.Generic.IComparer<>"
                && comparer.TypeArguments is [var compared] && compared == element
                && OptionalUnion.IsVoid(method.ReturnType),
            "Find" or "Any" => parameter.Type is IFunctionType { ParameterTypes: [var input], ReturnType: var result }
                && input == element && result.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName
                && (method.Name == "Find" ? OptionalUnion.InnerType(method.ReturnType) == element
                    : method.ReturnType.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName),
            _ => false,
        };
    }

    private static CallAdaptation Text(Method? method)
    {
        if(method is not { Modifiers.IsIntrinsic: true, DeclaringType.FullyQualifiedName: "Standard.String" })
        {
            return CallAdaptation.Direct;
        }

        var parameters = method.ParametersList.Select(parameter => parameter.Type).ToArray();
        if(!method.Modifiers.IsStatic)
        {
            if(method.Name is "IndexOf" or "LastIndexOf" or "IndexOfAny"
                && OptionalUnion.InnerType(method.ReturnType)?.FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName
                && SearchParameters(method.Name, parameters))
            {
                return CallAdaptation.TextIndex;
            }

            return method.Name is "StartsWith" or "EndsWith" && parameters is [var value] && Is(value, "Standard.String")
                && Is(method.ReturnType, "Standard.Boolean")
                ? CallAdaptation.TextComparison
                : CallAdaptation.Direct;
        }

        if(method.Name is "Join" or "Concat" && method.TypeParametersList.Count == 1
            && Is(method.ReturnType, "Standard.String")
            && parameters.Length == (method.Name == "Join" ? 2 : 1)
            && parameters[^1] is ConstructedType { Definition.FullyQualifiedName: "Standard.IEnumerable<>", TypeArguments: [var element] }
            && ReferenceEquals(element, method.TypeParametersList[0])
            && (method.Name == "Concat" || Is(OptionalUnion.InnerType(parameters[0]) ?? parameters[0], "Standard.String") || Is(parameters[0], "Standard.Char")))
        {
            return CallAdaptation.TextSequence;
        }

        return method.Name == "Format" && parameters is [var provider, var format, var args]
            && Is(method.ReturnType, "Standard.String")
            && Is(OptionalUnion.InnerType(provider) ?? provider, "System.IFormatProvider")
            && Is(format, "Standard.String")
            && args is ConstructedType { Definition.FullyQualifiedName: "Standard.Array<,>", TypeArguments: [UnknownType, _] }
            ? CallAdaptation.TextFormat
            : CallAdaptation.Direct;
    }

    private static bool SearchParameters(string name, IMistType[] parameters)
    {
        if(name == "IndexOfAny")
        {
            return parameters.Length is 1 or 2
                && parameters[0] is ConstructedType { Definition.FullyQualifiedName: "Standard.Array<,>", TypeArguments: [var element, _] }
                && Is(element, "Standard.Char")
                && (parameters.Length == 1 || Is(parameters[1], "Standard.Int32"));
        }

        return parameters switch
        {
            [var value] => Is(value, "Standard.Char"),
            [var value, var option] => (Is(value, "Standard.Char") || Is(value, "Standard.String"))
                && (Is(option, "System.StringComparison") || (name == "IndexOf" && Is(value, "Standard.Char") && Is(option, "Standard.Int32"))),
            _ => false,
        };
    }

    private static bool Is(IMistType type, string name)
    {
        return type.FullyQualifiedName == name;
    }
}