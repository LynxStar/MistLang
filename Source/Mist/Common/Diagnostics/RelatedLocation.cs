namespace Mist.Common.Diagnostics;

public enum RelatedRole
{
    PreviousDeclaration,
    Import,
    Constraint,
    CloneDefinition,
    Instantiation,
    GeneratedOutput,
    DependencyDeclaration,
    Move,
}

public readonly record struct RelatedLocation(RelatedRole Role, Location Location);