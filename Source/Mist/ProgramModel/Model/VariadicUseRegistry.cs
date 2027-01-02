using System.Collections.Immutable;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

/// <summary>
/// The pack widths each generic METHOD is called at, recorded as calls are bound.
/// <para>
/// Recorded rather than searched for because only a call site knows: a method's declaration names no
/// width, and an INFERRED call writes none -- the width is what overload resolution worked out.
/// </para>
/// <para>
/// A fact about the program, not about any target: emitting one C# method per width belongs to the
/// backend.
/// </para>
/// </summary>
internal sealed class VariadicUseRegistry
{
    private readonly VariadicUseLog log = new(BoundPacks.Instance);

    public void Record(Method method, IReadOnlyList<IMistType> typeArguments)
    {
        log.Record(method, typeArguments);
    }

    /// <summary>
    /// False when this method was already recorded at these widths.
    /// </summary>
    public bool Record(Method method, IReadOnlyList<int> observed)
    {
        return log.RecordWidths(method, observed);
    }

    public void Absorb(VariadicUseRegistry attempted)
    {
        log.Absorb(attempted.log);
    }

    public IEnumerable<(Method Method, IReadOnlyList<int> Widths)> All()
    {
        foreach(var group in log.Uses)
        {
            foreach(var observed in group.Widths)
            {
                yield return ((Method)group.Method, observed);
            }
        }
    }

    public IReadOnlyCollection<IReadOnlyList<int>> WidthsOf(Method method)
    {
        return log.WidthsOf(method);
    }

    private sealed class BoundPacks : IVariadicUseFacts
    {
        public static readonly BoundPacks Instance = new();

        public IMethod? SourceOf(IMethod method)
        {
            return ((Method)method).SourceDeclaration;
        }

        public bool IsPack(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).IsPack;
        }

        public ImmutableArray<IMistType>? ElementsOf(IMistType argument)
        {
            return argument is LiftedType { Value: TypePackValue pack } ? pack.Elements : null;
        }

        public bool IsSpread(IMistType element)
        {
            return element is SpreadType;
        }
    }
}