using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class WrittenModifiers
{
    private readonly SyntaxNode node;
    private readonly bool isAbsent;
    private readonly bool isReadonly;
    private readonly bool isPure;
    private readonly bool isLocal;
    private readonly Accessibility access;
    private readonly int accessCount;
    private readonly int disciplineCount;

    public WrittenModifiers(SyntaxNode node, ImmutableArray<ModifierNode> modifiers)
    {
        this.node = node;
        isAbsent = modifiers.IsDefault;
        if(isAbsent)
        {
            return;
        }

        foreach(var modifier in modifiers)
        {
            switch(modifier)
            {
                case PublicModifierModifierNode:
                    access = Accessibility.Public;
                    accessCount++;
                    break;
                case PrivateModifierModifierNode:
                    access = Accessibility.Private;
                    accessCount++;
                    break;
                case ProtectedModifierModifierNode:
                    access = Accessibility.Protected;
                    accessCount++;
                    break;
                case InternalModifierModifierNode:
                    access = Accessibility.Internal;
                    accessCount++;
                    break;
                case AffineModifierModifierNode:
                    Discipline = SubstructuralDiscipline.Affine;
                    disciplineCount++;
                    break;
                case LinearModifierModifierNode:
                    Discipline = SubstructuralDiscipline.Linear;
                    disciplineCount++;
                    break;
                case RelevantModifierModifierNode:
                    Discipline = SubstructuralDiscipline.Relevant;
                    disciplineCount++;
                    break;
                case SealedModifierModifierNode:
                    IsSealed = true;
                    break;
                case StaticModifierModifierNode:
                    IsStatic = true;
                    break;
                case ReadonlyModifierModifierNode:
                    isReadonly = true;
                    break;
                case PureModifierModifierNode:
                    isPure = true;
                    break;
                case LocalModifierModifierNode:
                    isLocal = true;
                    break;
                case StampableModifierModifierNode:
                    IsStampable = true;
                    break;
                case AsyncModifierModifierNode:
                    IsAsync = true;
                    break;
                case IntrinsicModifierModifierNode:
                    IsIntrinsic = true;
                    break;
                case OwnedModifierModifierNode:
                    IsOwned = true;
                    break;
                case RefModifierModifierNode:
                    IsRef = true;
                    break;
            }
        }
    }

    public bool IsSealed { get; }

    public bool IsStatic { get; }

    public bool IsStampable { get; }

    public bool IsAsync { get; }

    public bool IsIntrinsic { get; }

    public bool IsOwned { get; }

    public bool IsRef { get; }

    public SubstructuralDiscipline Discipline { get; }

    public ModifierJudgment Declared(IMistType? declaringType)
    {
        var findings = new List<ModifierFinding>();
        if(!isAbsent)
        {
            if(disciplineCount > 1)
            {
                findings.Add(new ModifierFinding(ModifierRefusal.ConflictingDisciplines));
            }

            if(IsStampable && (IsRef || node is not TypeBodyDeclarationNode { Keyword: StructKeywordTypeKeywordNode }))
            {
                findings.Add(new ModifierFinding(ModifierRefusal.StampableOffStruct));
            }

            JudgePurity(findings);
        }

        return new ModifierJudgment(AccessibilityIn(declaringType), isReadonly || isPure, isPure, isLocal, returnsReadonlyRef: false, findings);
    }

    public ModifierJudgment Inherited(IGenericDeclaration host)
    {
        var returnsReadonlyRef = node is MethodDeclarationNode && IsRef && isReadonly
            && (host is IClassType or IExtensionBlock || (host is IStructType && IsStatic));
        var endsReadonly = (isReadonly || isPure) && !returnsReadonlyRef;
        var findings = new List<ModifierFinding>();
        if(host is not IMemberType owner)
        {
            return new ModifierJudgment(AccessibilityIn(declaringType: null), endsReadonly, isPure, isLocal, returnsReadonlyRef, findings);
        }

        if(owner.Modifiers.IsPure && node is not FieldDeclarationNode)
        {
            if(isLocal && !isPure)
            {
                findings.Add(new ModifierFinding(ModifierRefusal.PureAndLocal));
            }
            else if(!isPure && !returnsReadonlyRef && isReadonly)
            {
                findings.Add(new ModifierFinding(ModifierRefusal.ReadonlyImpliedByPure));
            }

            return new ModifierJudgment(AccessibilityIn(owner), isReadonly: true, isPure: true, isLocal, returnsReadonlyRef, findings);
        }

        var endsLocal = isLocal || (owner.Modifiers.IsLocal && !IsStatic && !isPure && InheritsLocal(node));
        return new ModifierJudgment(AccessibilityIn(owner), endsReadonly || owner.Modifiers.IsReadonly, isPure, endsLocal, returnsReadonlyRef, findings);
    }

    private void JudgePurity(List<ModifierFinding> findings)
    {
        if(isPure && isLocal)
        {
            findings.Add(new ModifierFinding(ModifierRefusal.PureAndLocal));
        }

        if(isPure && isReadonly)
        {
            findings.Add(new ModifierFinding(ModifierRefusal.ReadonlyImpliedByPure));
        }

        if(isPure && Misplaced(node, isLocal: false) is { } purePlace)
        {
            findings.Add(new ModifierFinding(ModifierRefusal.MisplacedPurity, "pure", purePlace, AliasHint(node)));
        }

        if(!isLocal)
        {
            return;
        }

        if(Misplaced(node, isLocal: true) is { } localPlace)
        {
            findings.Add(new ModifierFinding(ModifierRefusal.MisplacedPurity, "local", localPlace, string.Empty));
        }
        else if(node is ConstructorDeclarationNode || IsStatic)
        {
            findings.Add(new ModifierFinding(ModifierRefusal.LocalWithoutInstance));
        }
    }

    private Accessibility AccessibilityIn(IMistType? declaringType)
    {
        return accessCount switch
        {
            1 => access,
            > 1 => Accessibility.Public,
            _ when node is ConstructorDeclarationNode => Accessibility.Public,
            _ => declaringType switch
            {
                null => Accessibility.Internal,
                IAbstractType or IEnumType => Accessibility.Public,
                _ => Accessibility.Private,
            },
        };
    }

    private static bool InheritsLocal(SyntaxNode node)
    {
        return node is MethodDeclarationNode
            or BlockPropertyPropertyDeclarationNode
            or ExpressionBodiedPropertyPropertyDeclarationNode
            or IndexerDeclarationNode;
    }

    private static string? Misplaced(SyntaxNode node, bool isLocal)
    {
        return node switch
        {
            TypeBodyDeclarationNode or ConstructorDeclarationNode or LocalFunctionDeclarationNode => null,
            _ when InheritsLocal(node) => null,
            OperatorDeclarationNode => isLocal ? "an operator" : null,
            CastOperatorDeclarationNode => isLocal ? "a cast operator" : null,
            FieldDeclarationNode => "a field",
            TypeAliasDeclarationNode => "a type alias",
            NewtypeDeclarationNode => "a newtype",
            EnumDeclarationNode => "an enum",
            AssociatedTypeSlotDeclarationNode => "an associated type",
            _ => "this declaration",
        };
    }

    private static string AliasHint(SyntaxNode node)
    {
        return node is FieldDeclarationNode or TypeAliasDeclarationNode
            ? " A pure function type is written after the type's name, 'type Step = pure func<int, int>;', and a field names the alias."
            : string.Empty;
    }
}