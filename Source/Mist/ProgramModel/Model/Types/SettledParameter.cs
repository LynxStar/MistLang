namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// A type parameter as a closing that mentions it leaves it. Where a struct nested in <c>B</c> of <c>Y</c> derives from
/// a struct of <c>B</c> of <c>(Y, int)</c>, the members it absorbs mean one thing by <c>Y</c> and the closed types they
/// become mean another, though both are the same declaration's parameter. Closing a type once more must change only the
/// first, so the second is this stand-in, which C# spells as the parameter it stands for.
/// </summary>
internal sealed class SettledParameter : TypeParameter
{
    public SettledParameter(TypeParameter written)
        : base(written.Name, written.Ordinal, written.Scope, written.DeclaringType)
    {
        Written = written;
        DeclaringMethod = written.DeclaringMethod;
        ProjectedOwnership = written.ProjectedOwnership;
        Domain = written.Domain;
        IsDependent = written.IsDependent;
        Refinement = written.Refinement;
        RefinementNode = written.RefinementNode;
        ValueProperty = written.ValueProperty;
    }

    public TypeParameter Written { get; }

    public override List<TypeParameterConstraint> ConstraintsList => Written.ConstraintsList;
}