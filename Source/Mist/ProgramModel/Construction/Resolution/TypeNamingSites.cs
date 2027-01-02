using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Finds where a name is written by walking C# scopes, and reads a naming's entities as their C# classes. It goes
/// when scopes and declared types are Mist's.
/// </summary>
internal static class TypeNamingSites
{
    extension(TypeNaming naming)
    {
        public DeclaredType Named => (DeclaredType)naming.NamedType;

        public MistType? Owner => (MistType?)naming.WrittenIn;

        public MistAssembly? Assembly => (MistAssembly?)naming.WrittenFor;
    }

    public static void Record(this TypeNamingRegistry registry, IMistType named, Scope scope, SyntaxNode node)
    {
        if(named is not DeclaredType declared)
        {
            return;
        }

        MistType? owner = null;
        MistAssembly? assembly = null;

        for(var current = scope; current is not null; current = current.Parent)
        {
            switch(current)
            {
                case CloneScope:
                    return;

                case TypeScope type:
                    owner ??= type.Type;
                    break;

                case AssemblyScope unit:
                    assembly = unit.Assembly;
                    break;
            }
        }

        registry.Add(new TypeNaming(declared, node, owner, assembly));
    }
}