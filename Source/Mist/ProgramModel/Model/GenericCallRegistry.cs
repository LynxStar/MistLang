using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Model;

/// <summary>
/// The type arguments every call to a generic method was bound with, recorded for the reason
/// <see cref="VariadicUseRegistry"/> records widths. Arguments written inside a generic body are
/// recorded as they were bound, still open; what a target does with them is no part of this.
/// </summary>
internal sealed class GenericCallRegistry
{
    private readonly GenericCallLog log = new(DeclaredBlocks.Instance);

    public void Record(Method method, IReadOnlyList<IMistType> typeArguments)
    {
        log.Record(method, typeArguments);
    }

    public void Absorb(GenericCallRegistry attempted)
    {
        log.Absorb(attempted.log);
    }

    /// <summary>
    /// The calls of an extension method that declares no type parameter in a block that does. The called method holds
    /// what the receiver closed the block's parameters with.
    /// </summary>
    public IReadOnlyList<Method> OfBlocks()
    {
        return new RecordedView<Method>(log.BlockCalls);
    }

    public void Record(ExtensionPropertyAccessExpression read)
    {
        log.RecordRead(read);
    }

    public IReadOnlyList<ExtensionPropertyAccessExpression> Reads()
    {
        return new RecordedView<ExtensionPropertyAccessExpression>(log.BlockReads);
    }

    public IEnumerable<(Method Method, IReadOnlyList<IMistType> TypeArguments)> All()
    {
        foreach(var group in log.Calls)
        {
            foreach(var typeArguments in group.Arguments)
            {
                yield return ((Method)group.Method, typeArguments);
            }
        }
    }

    private sealed class DeclaredBlocks : IGenericCallFacts
    {
        public static readonly DeclaredBlocks Instance = new();

        public IExtensionBlock? BlockOf(IMethod method)
        {
            return ((Method)method).DeclaringBlock;
        }
    }
}