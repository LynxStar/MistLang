using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    internal Action<ConcreteType>? CompleteProjectionStorage { get; set; }

    internal static int GetTypeArgumentArity(TypeArgumentListNode? typeArgList)
    {
        if(typeArgList is null)
        {
            return 0;
        }

        return 1 + typeArgList.TypeArguments.Length;
    }

    internal static string BuildArityName(string baseName, int arity)
    {
        var commas = new string(',', arity - 1);
        return $"{baseName}<{commas}>";
    }

    public IReadOnlyList<IMistType> ResolveTypeArguments(TypeArgumentListNode typeArgList, Scope scope)
    {
        return ResolveArguments(typeArgList, scope, parameters: null);
    }

    public IReadOnlyList<IMistType> ResolveTypeArguments(TypeArgumentListNode syntax, Scope scope, IMistType definition)
    {
        var parameters = (definition as IHasTypeParameters)?.TypeParametersList;
        var isArray = definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
        return TypeArgumentResolution.ResolveJudgingSpreads(syntax, parameters, isArray, new ArgumentEntities(this, scope, definition));
    }

    /// <summary>
    /// An integral argument lifts as an <c>int</c> whatever slot it closes, so the lifted type does not
    /// vary with the literal's spelling; <see cref="TypeInterner.ReadOf"/> restores the slot's primitive.
    /// </summary>
    public IMistType LiftInt(long value)
    {
        return context.ProgramModel.TypeInterner.LiftLiteral(LookupWellKnown(WellKnownTypes.Int32), value);
    }

    private IReadOnlyList<IMistType> ResolveArguments(TypeArgumentListNode syntax, Scope scope, IReadOnlyList<TypeParameter>? parameters)
    {
        return TypeArgumentResolution.Resolve(syntax, parameters, isArray: false, new ArgumentEntities(this, scope, definition: null));
    }
}