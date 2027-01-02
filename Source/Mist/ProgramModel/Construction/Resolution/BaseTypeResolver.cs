using Mist.Generated;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class BaseTypeResolver(BuilderContext context, ScopeResolver scopeResolver)
{
    private readonly BaseListClassification classification = new();

    public void Resolve(TypeDeclarationNode typeDecl, MemberType typeDef)
    {
        classification.Classify(typeDecl, typeDef, new BaseListEntities(context, scopeResolver, typeDef));
    }
}