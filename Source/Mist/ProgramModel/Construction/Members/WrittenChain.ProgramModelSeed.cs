using Mist.Generated;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Members;

internal readonly struct WrittenChain
{
    public ConstructorChainKind Kind { get; }
    public ConstructorChainNode? Node { get; }
    public ArgumentListNode? Arguments { get; }

    public WrittenChain(ConstructorChainKind kind, ConstructorChainNode? node, ArgumentListNode? arguments)
    {
        Kind = kind;
        Node = node;
        Arguments = arguments;
    }

    public static WrittenChain Read(ConstructorChainNode? node)
    {
        return node switch
        {
            ThisChainConstructorChainNode own => new WrittenChain(ConstructorChainKind.This, node, own.Arguments),
            BaseChainConstructorChainNode inherited => new WrittenChain(ConstructorChainKind.Base, node, inherited.Arguments),
            _ => new WrittenChain(ConstructorChainKind.None, node, null),
        };
    }
}