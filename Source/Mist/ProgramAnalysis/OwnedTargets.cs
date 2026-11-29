using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal enum OwnedTarget
{
    Binding,
    Field,
    Slot,
    This,
    Setter,
    Reference,
}

internal sealed record OwnedStore(OwnedTarget Kind, string Destination);

/// <summary>
/// The Owning_Slot a store writes (ownership-v3 glossary): an owned local, an owned field, a <c>borrowed ref</c> parameter,
/// the whole of an owned <c>this</c>, a .NET setter, which takes what it is given (11.1), a Mist setter of an Owned_Value
/// type, which takes one although 1.11 refuses its declaration, or the place a ref-returning member names. A <c>ref</c> local
/// stands for what its declaration names, through any number of ref locals, so a store through one has the verdict of the
/// same store written to that place, whatever it is; a ref local whose referent is not an Owning_Slot names no owned
/// destination.
/// </summary>
internal static class OwnedTargets
{
    public static OwnedStore? Of(Expression target, Func<LocalVariable, bool> owns, Func<LocalVariable, Expression?> referent, CloneDerivation clones)
    {
        return Of(OwnershipAnalyzer.Unwrapped(target), owns, referent, clones, []);
    }

    public static bool TakesGiven(Expression target, CloneDerivation clones)
    {
        return ForeignMembers.Setter(target) is not null || (ForeignMembers.Written(target) is not null && OwnedTypes.IsOwnedValue(target.Type, clones));
    }

    public static bool TakesGiven(Property property, CloneDerivation clones)
    {
        return ForeignMembers.Is(property) || OwnedTypes.IsOwnedValue(property.Type, clones);
    }

    public static Func<LocalVariable, Expression?> Referents(object root)
    {
        var declared = BodyWalker.DescendantsAndSelf(root).OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local.IsRef && declaration.Initializer is not null)
            .ToDictionary<LocalDeclarationStatement, LocalVariable, Expression>(declaration => declaration.Local, declaration => declaration.Initializer!, ReferenceEqualityComparer.Instance);
        return local => declared.TryGetValue(local, out var named) ? named : null;
    }

    private static OwnedStore? Of(Expression target, Func<LocalVariable, bool> owns, Func<LocalVariable, Expression?> referent, CloneDerivation clones, HashSet<LocalVariable> seen)
    {
        return target switch
        {
            LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } => seen.Add(alias) && referent(alias) is { } named
                && Of(OwnershipAnalyzer.Unwrapped(named), owns, referent, clones, seen) is { } through
                    ? through with { Destination = $"the owned slot '{alias.Name}' refers to" }
                    : null,
            LocalReferenceExpression { Local: { Parameter.Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } } slot } when OwnedTypes.IsOwnedValue(slot.Type, clones)
                => new OwnedStore(OwnedTarget.Slot, $"borrowed ref parameter '{slot.Name}'"),
            LocalReferenceExpression { Local: { IsRef: false } local } when owns(local) => new OwnedStore(OwnedTarget.Binding, $"owned binding '{local.Name}'"),
            FieldReferenceExpression or MemberAccessExpression when OwnedSlots.IsOwned(target)
                => new OwnedStore(OwnedTarget.Field, $"owned field '{FieldName(target)}'"),
            ThisExpression when OwnedTypes.IsOwnedValue(target.Type, clones) => new OwnedStore(OwnedTarget.This, "'this'"),
            InvocationExpression { Signature.Modifiers.IsRef: true } or IndexExpression { Indexer.Modifiers.IsRef: true }
                or MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsRef: true } } or PropertyReferenceExpression { Property.Modifiers.IsRef: true }
                when seen.Count > 0 => new OwnedStore(OwnedTarget.Reference, "the place it refers to"),
            _ when TakesGiven(target, clones) => new OwnedStore(OwnedTarget.Setter, $"'{OwnershipFlow.Spelled(target) ?? "the location"}'"),
            _ => null,
        };
    }

    private static string FieldName(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => field.Name,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field.Name,
            _ => "it",
        };
    }
}