using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// The members one CLR type supplies to its shell. The shell alone owes what the CLR type says by itself; what names
/// another type needs <paramref name="resolver"/>, which exists only once every shell does.
/// </summary>
internal sealed class ProjectedMembers(Type clrType, AmbientTypeResolver? resolver) : MemberSupply
{
    public override void Supply(MemberType type, MemberParts part)
    {
        switch(part)
        {
            case MemberParts.Requirements:
                ((ConcreteType)type).HasRequiredMembers = TypeProjector.HasRequiredMembers(clrType);
                break;

            case MemberParts.Names:
                TypeProjector.NameDeclarations(type, clrType);
                break;

            case MemberParts.Declarations:
                Declare(type, Resolver());
                break;

            case MemberParts.Attributes:
                AttributeProjector.Project(clrType, type.AttributesList, type.Scope, Resolver());
                SentinelAttributes.ApplyTypeAttributes(clrType, type.AttributesList);
                break;

            case MemberParts.SlotRestatements:
                NativeSlotOverrides.Project((AbstractType)type, clrType, Resolver());
                break;

            case MemberParts.DropKind:
                ((ConcreteType)type).IsDisposableDrop = DisposableDetector.DropsByDisposing((ConcreteType)type);
                break;

            default:
                throw new InvalidOperationException($"ICE: a projected type owes no '{part}'.");
        }
    }

    private void Declare(MemberType type, AmbientTypeResolver resolving)
    {
        PropertyProjector.Project(type, clrType, resolving);
        IndexerProjector.Project(type, clrType, resolving);
        MethodProjector.Project(type, clrType, resolving);
        OperatorProjector.Project(type, clrType, resolving);

        if(type is ConcreteType concrete)
        {
            FieldProjector.Project(concrete, clrType, resolving);
            ConstructorProjector.Project(concrete, clrType, resolving);
        }
    }

    private AmbientTypeResolver Resolver()
    {
        return resolver ?? throw new InvalidOperationException(
            $"ICE: the members of '{clrType.FullName}' were read before every ambient type had a shell.");
    }
}