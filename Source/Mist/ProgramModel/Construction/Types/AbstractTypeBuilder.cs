using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed partial class AbstractTypeBuilder : MemberTypeBuilder
{
    private readonly TypeSlotBuilder typeSlotBuilder;
    private readonly AbstractDeclaration declaration = new(ReferenceEqualityComparer.Instance);

    public AbstractTypeBuilder(BuilderContext context, ScopeResolver scopeResolver)
        : base(context, scopeResolver)
    {
        typeSlotBuilder = new TypeSlotBuilder(context, ConstraintResolver);
    }

    public void Build(AbstractType typeDef)
    {
        declaration.Build(typeDef, (BodyTypeTypeDeclarationNode)typeDef.DeclarationNode!, new Site(this, typeDef));
    }

    public void Prepare(AbstractType typeDef)
    {
        declaration.Prepare(typeDef, typeDef.DeclarationNode, new Site(this, typeDef));
    }
}