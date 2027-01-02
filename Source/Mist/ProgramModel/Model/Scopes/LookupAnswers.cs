using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal interface IMemberResult
{
    LookupResult Within(IMistType? encloser, bool isWithinEncloser);
}

internal class LookupResult
{
    protected LookupResult(IMistType? encloser, bool isWithinEncloser)
    {
        Encloser = encloser;
        IsWithinEncloser = isWithinEncloser;
    }

    public IMistType? Encloser { get; }

    public bool IsWithinEncloser { get; }
}

/// <param name="path">
/// See <see cref="FieldResult.Path"/>; empty for everything but a nested type reached
/// through a base of the type the lookup started from.
/// </param>
/// <param name="closedParameter">
/// The parameter <see cref="Type"/> stands in for, when a scope answers a parameter's name with what closes it.
/// </param>
internal sealed class TypeResult(
    IMistType found, IReadOnlyList<IConstructedType>? path, bool isFailed, ITypeParameter? closedParameter) : LookupResult(null, false)
{
    public TypeResult(IMistType found)
        : this(found, null, false, null)
    {
    }

    public TypeResult(IMistType found, IReadOnlyList<IConstructedType>? path)
        : this(found, path, false, null)
    {
    }

    public IMistType Type { get; } = found;

    public IReadOnlyList<IConstructedType>? Path { get; } = path;

    public bool IsFailed { get; } = isFailed;

    public ITypeParameter? ClosedParameter { get; } = closedParameter;
}

internal sealed class FieldResult : LookupResult, IMemberResult
{
    public FieldResult(IField declared, IMistType declaringType, IReadOnlyList<IConstructedType> path)
        : this(declared, declaringType, path, null, 0, null, false)
    {
    }

    private FieldResult(
        IField declared, IMistType declaringType, IReadOnlyList<IConstructedType> path, ITupleType? tupleShape, int tupleIndex,
        IMistType? encloser, bool isWithinEncloser)
        : base(encloser, isWithinEncloser)
    {
        Declared = declared;
        DeclaringType = declaringType;
        Path = path;
        TupleShape = tupleShape;
        TupleIndex = tupleIndex;
    }

    public IField Declared { get; }

    /// <summary>
    /// Where it was found, which is not necessarily where the lookup started -- it may be a base type.
    /// </summary>
    public IMistType DeclaringType { get; }

    /// <summary>
    /// The constructed bases stepped through to reach it, outermost first, empty when it is declared on
    /// the type the lookup started from. Recorded rather than applied because this layer holds no
    /// substitution: a constructed base binds the base's parameters to the deriving type's, which is only
    /// half of what a member's type needs, the receiver's own arguments being the other half and known
    /// only to the caller. Composing the two is
    /// <see cref="TypeSubstitution.ForMember"/>.
    /// </summary>
    public IReadOnlyList<IConstructedType> Path { get; }

    public ITupleType? TupleShape { get; }

    public int TupleIndex { get; }

    public LookupResult Within(IMistType? encloser, bool isWithinEncloser)
    {
        return new FieldResult(Declared, DeclaringType, Path, TupleShape, TupleIndex, encloser, isWithinEncloser);
    }

    public FieldResult AtTuplePosition(ITupleType shape, int index)
    {
        return new FieldResult(Declared, DeclaringType, Path, shape, index, Encloser, IsWithinEncloser);
    }

    public FieldResult Along(IReadOnlyList<IConstructedType> path)
    {
        return new FieldResult(Declared, DeclaringType, path, TupleShape, TupleIndex, Encloser, IsWithinEncloser);
    }

    public FieldResult Reading(IField declared)
    {
        return new FieldResult(declared, DeclaringType, Path, TupleShape, TupleIndex, Encloser, IsWithinEncloser);
    }
}

internal sealed class PropertyResult : LookupResult, IMemberResult
{
    public PropertyResult(IProperty declared, IMistType declaringType, IReadOnlyList<IConstructedType> path)
        : this(declared, declaringType, path, null, false)
    {
    }

    private PropertyResult(
        IProperty declared, IMistType declaringType, IReadOnlyList<IConstructedType> path, IMistType? encloser, bool isWithinEncloser)
        : base(encloser, isWithinEncloser)
    {
        Declared = declared;
        DeclaringType = declaringType;
        Path = path;
    }

    public IProperty Declared { get; }

    public IMistType DeclaringType { get; }

    public IReadOnlyList<IConstructedType> Path { get; }

    public LookupResult Within(IMistType? encloser, bool isWithinEncloser)
    {
        return new PropertyResult(Declared, DeclaringType, Path, encloser, isWithinEncloser);
    }

    public PropertyResult Along(IReadOnlyList<IConstructedType> path)
    {
        return new PropertyResult(Declared, DeclaringType, path, Encloser, IsWithinEncloser);
    }
}

/// <summary>Several declarations in one unit of lookup, or several extension properties, matched the same name.</summary>
internal sealed class AmbiguousResult(IReadOnlyList<LookupResult> candidates, int depth) : LookupResult(null, false)
{
    public IReadOnlyList<LookupResult> Candidates { get; } = candidates;

    public int Depth { get; } = depth;
}

internal sealed class NotFoundResult() : LookupResult(null, false);