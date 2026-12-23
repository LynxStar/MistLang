using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// What CLR code constructs by reflection, read from the annotations .NET gives its trimmer: a type parameter or a
/// <c>System.Type</c> whose constructors a member names, and a member that reaches code no reference names, which is how
/// deserializers are marked, some only on the member that reads, so a constructor counts as marked when a member of
/// the type it builds is. <see cref="TypeParameter.ClrConstructs"/> holds the answer for a type parameter. A type
/// passed as a value is known only where it is written there, so any other yields <see cref="UnknownType"/>, which stands
/// for every type. A member marked that way, or one that names constructors nothing public reaches, may also make the
/// object without running a constructor, and nothing in the annotations tells such a member from one that runs it.
/// An attribute whose assembly the program does not reference has no name to read, so it counts as every annotation here.
/// </summary>
internal static class ClrConstruction
{
    public const string Unreferenced = "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute";

    public const string AccessedMembers = "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";

    private const int AnyConstructor = 7;

    private const int HiddenConstructors = 4;

    public static bool NamesConstructors(string? attribute, object? members)
    {
        return Names(attribute, members, AnyConstructor);
    }

    public static bool NamesHiddenConstructors(string? attribute, object? members)
    {
        return Names(attribute, members, HiddenConstructors);
    }

    private static bool Names(string? attribute, object? members, int constructors)
    {
        return attribute == AccessedMembers && members is int named && (named & constructors) != 0;
    }

    public static IEnumerable<ClrConstructed> ByTypeValue(IEnumerable<object> nodes)
    {
        foreach(var node in nodes)
        {
            var (method, values) = node switch
            {
                InvocationExpression call => (call.Method, call.Arguments),
                NewExpression creation => (creation.Constructor, creation.Arguments),
                FunctionReferenceExpression group => (group.Method, null),
                _ => (null, null),
            };

            if(method is null || !IsClr(method) || !Constructs(method, NamesConstructors))
            {
                continue;
            }

            var maySkip = Constructs(method, NamesHiddenConstructors);

            foreach(var value in values?.Where(value => IsTypeValue(value.Type)) ?? [null])
            {
                yield return new ClrConstructed(value is TypeLiteralExpression literal ? literal.ReferencedType : UnknownType.Instance, maySkip);
            }
        }
    }

    private static bool Constructs(Method method, Func<string?, object?, bool> names)
    {
        var unreferenced = ReachesUnreferenced(method) || (method is Constructor && Members(method.DeclaringType).Any(ReachesUnreferenced));
        return method.ParametersList.Exists(parameter => IsTypeValue(parameter.Type) && (unreferenced || parameter.ClrHidesAttribute || parameter.AttributesList.Exists(attribute =>
            names(attribute.AttributeType.FullyQualifiedName, attribute.PositionalArguments.FirstOrDefault()))));
    }

    private static bool IsClr(Method method)
    {
        return method.Modifiers.IsClrProjected || method is Constructor { DeclaringType: MistType { Assembly.Kind: MistAssemblyKind.Ambient } };
    }

    private static bool ReachesUnreferenced(Method method)
    {
        return method.ClrHidesAttribute || method.AttributesList.Exists(attribute => attribute.AttributeType.FullyQualifiedName == Unreferenced);
    }

    private static IEnumerable<Method> Members(IMistType? type)
    {
        for(var owner = type; owner is not null && Defaultability.DeclarationOf(owner) is { } declaration; owner = declaration.BaseType)
        {
            foreach(var method in declaration.MethodsList)
            {
                yield return method;
            }
        }
    }

    private static bool IsTypeValue(IMistType type)
    {
        return BodyEmitter.Unaliased(type) is var named
            && (named.FullyQualifiedName is "System.Type" or "Standard.Type" || (named is UnionType union && union.Constituents.Any(IsTypeValue)));
    }
}

internal sealed record ClrConstructed(IMistType Type, bool MaySkipConstructor);