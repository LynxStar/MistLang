using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// What CLR code constructs by reflection, read from the annotations .NET gives its trimmer: a type parameter or a
/// <c>System.Type</c> whose constructors a member names, and a member that reaches code no reference names, which is how
/// deserializers are marked. <see cref="TypeParameter.ClrConstructs"/> holds the answer for a type parameter. A type
/// passed as a value is known only where it is written there, so any other yields <see cref="UnknownType"/>, which stands
/// for every type.
/// </summary>
internal static class ClrConstruction
{
    public const string Unreferenced = "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute";

    private const int AnyConstructor = 7;

    public static bool NamesConstructors(string? attribute, object? members)
    {
        return attribute == "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute" && members is int named && (named & AnyConstructor) != 0;
    }

    public static IEnumerable<IMistType> ByTypeValue(IEnumerable<object> nodes)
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

            if(method is not { Modifiers.IsClrProjected: true } || !Constructs(method))
            {
                continue;
            }

            foreach(var value in values?.Where(value => IsTypeValue(value.Type)) ?? [null])
            {
                yield return value is TypeLiteralExpression literal ? literal.ReferencedType : UnknownType.Instance;
            }
        }
    }

    private static bool Constructs(Method method)
    {
        var unreferenced = method.AttributesList.Exists(attribute => attribute.AttributeType.FullyQualifiedName == Unreferenced);
        return method.ParametersList.Exists(parameter => IsTypeValue(parameter.Type) && (unreferenced || parameter.AttributesList.Exists(attribute =>
            NamesConstructors(attribute.AttributeType.FullyQualifiedName, attribute.PositionalArguments.FirstOrDefault()))));
    }

    private static bool IsTypeValue(IMistType type)
    {
        return BodyEmitter.Unaliased(type) is var named
            && (named.FullyQualifiedName is "System.Type" or "Standard.Type" || (named is UnionType union && union.Constituents.Any(IsTypeValue)));
    }
}