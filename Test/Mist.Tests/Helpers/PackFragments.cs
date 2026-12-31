using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class PackFragments
{
    public PackFragments()
    {
        _ = Types.RegisterArray();
    }

    public TypeResolutionFragments Types { get; } = new();

    public BindingFragments Binding => Types.Binding;

    public ClassType Int => Binding.Built.Type("Int32");

    public ClassType Text => Binding.Built.Type("String");

    public ClassType Bool => Binding.Built.Type("Boolean");

    public MistType PackDomain => (MistType)Types.Resolver.ConstructArray(Binding.Built.Type("Type"), length: null);

    public ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        Binding.Register(type);
        return type;
    }

    public TypeParameter Pack(string name, Scope scope, int ordinal = 0, MistType? owner = null)
    {
        return new TypeParameter(name, ordinal, scope, owner)
        {
            IsDependent = true,
            PackKind = TypePackKind.Unbracketed,
            Domain = PackDomain,
        };
    }

    public LiftedType PackValue(TypeParameter pack, params IMistType[] elements)
    {
        return Binding.Built.Interner.LiftPack(pack.Domain!, new TypePackValue(elements));
    }

    public TupleType OpenTuple(TypeParameter pack)
    {
        return Binding.Built.Interner.GetOrCreateTupleType([new SpreadType(pack)]);
    }

    public AbstractType BuildAbstract(string name, string declaration)
    {
        var node = Assert.IsType<BodyTypeTypeDeclarationNode>(
            ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeDeclaration));
        var type = new AbstractType(name, "Probe", Binding.Types, null, node);
        Binding.Register(type);
        TypeParameterPopulator.Populate(type, type.Scope, type, node.TypeBody.TypeParams, Binding.Diagnostics, Binding.Builder.Domains);
        new AbstractTypeBuilder(Binding.Builder, Binding.Builder.Resolver).Build(type);
        return type;
    }
}