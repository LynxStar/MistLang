using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// The members of a projected class that need its element by value: one that closes an ordinary generic over it, hands
/// out an ordinary array of it, binds a stored element by value, or uses such a member. A projection whose element is
/// always moved or lent has none of them. One that owns its element offers each where the closing can copy it.
/// </summary>
internal sealed class CopyingMembers
{
    private readonly HashSet<SyntaxNode> found = new(ReferenceEqualityComparer.Instance);

    private CopyingMembers(TypeBodyDeclarationNode body, string slot, Func<string, int, IMistType?> definition)
    {
        var methods = body.Members.OfType<MethodMemberMemberDeclarationNode>().Select(member => member.Method).Where(method => !IsConditioned(method, slot)).ToList();
        var nested = body.Members.OfType<NestedBodyTypeMemberMemberDeclarationNode>().Select(member => member.NestedBody).ToList();
        found.UnionWith(methods.Where(method => Copies(method, slot, definition) || ReturnsOrdinaryArray(method, slot)));
        found.UnionWith(nested.Where(type => type.TypeParams is null && Copies(type, slot, definition)));

        found.UnionWith(body.BaseClause is null ? [] : body.BaseList.Children().OfType<BaseTypeRefNode>()
            .Where(listed => definition(Name(listed.Name), listed.TypeArgs is { } arguments ? arguments.TypeArguments.Length + 1 : 0) is not ConcreteType && Copies(listed, slot, definition)));

        var byName = methods.ToLookup(method => (method.Name.Lexeme, Count(method.Parameters)));
        var types = nested.Where(found.Contains).Select(type => type.Name.Lexeme).ToHashSet(StringComparer.Ordinal);
        var pending = true;
        while(pending)
        {
            var reached = methods.Where(method => !found.Contains(method) && Descendants(method).Any(uses)).ToList();
            found.UnionWith(reached);
            pending = reached.Count > 0;
        }

        bool uses(SyntaxNode node)
        {
            return node switch
            {
                NamedSingleTypeRefSingleTypeRefNode { TypeArgs: null } named => types.Contains(Name(named.Name)),
                PostfixNode { Target: IdentifierExpressionPrimaryNode called, Suffix: [InvocationSuffixPostfixSuffixNode call, ..] } => copying(called.Name.Lexeme, call.Arguments),
                PostfixNode { Target: ThisExpressionPrimaryNode, Suffix: [MethodCallSuffixPostfixSuffixNode call, ..] } => copying(call.Name.Lexeme, call.Arguments),
                _ => false,
            };
        }

        bool copying(string name, ArgumentListNode? arguments)
        {
            var family = byName[(name, arguments is null ? 0 : arguments.Children().Count())].ToList();
            return family.Count > 0 && family.TrueForAll(found.Contains);
        }
    }

    public static bool NeedsCopy(ClassType holder, SyntaxNode member, ScopeResolver resolver)
    {
        return Of(holder, resolver)?.found.Contains(member) == true;
    }

    public static CopyAccess Access(object? holder, SyntaxNode member, ScopeResolver resolver)
    {
        return holder is ClassType { DisciplineSlot: not null } projected && NeedsCopy(projected, member, resolver)
            ? AccessOf(projected) : CopyAccess.Always;
    }

    public static CopyAccess AccessOf(ClassType holder)
    {
        return holder.ProjectionMode switch
        {
            OwnershipKind.Unrestricted => CopyAccess.Always,
            OwnershipKind.Owned when holder.IsUndisciplinedProjection || (holder is { ProjectionSource: null, DisciplineSlot: { } slot, DeclarationNode: BodyTypeTypeDeclarationNode body }
                && Bounds(body.TypeBody.Constraints, slot.Name).Any(constraint => constraint is OwnedConstraintConstraintNode)) => CopyAccess.WhereCopied,
            _ => CopyAccess.Never,
        };
    }

    public static TypeParameter CopiedSlot(ClassType holder)
    {
        if(holder.CopiedSlot is { } made)
        {
            return made;
        }

        var slot = holder.DisciplineSlot!;
        var copied = new TypeParameter(slot.Name, slot.Ordinal, holder.Scope, holder) { EnclosingParameter = slot };
        copied.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Copied));
        return holder.CopiedSlot = copied;
    }

    public static bool Conforms(MemberType declaration, IMistType listed, TypeSubstitution closing)
    {
        return declaration is not ClassType { CopiedSlot: { } copied } holder || !TypeParameterOccurrences.Mentions(listed, copied)
            || ConstraintAnalyzer.Admits(closing.Apply(copied, interner: null), copied.ConstraintsList[0], closing, new(), (holder.ProjectionSource ?? holder).ProjectionClones);
    }

    private static CopyingMembers? Of(ClassType holder, ScopeResolver resolver)
    {
        var source = holder.ProjectionSource ?? holder;
        return source.DisciplineSlot is { } slot && source is { CloneSource: null, DeclarationNode: BodyTypeTypeDeclarationNode body }
            ? source.CopyingMembers ??= new CopyingMembers(body.TypeBody, slot.Name, (name, arity) => resolver.FindGenericDefinition(name, arity, source.Scope))
            : null;
    }

    private static bool IsConditioned(MethodDeclarationNode method, string slot)
    {
        return (method.TypeParams is { } own && own.TypeParameters.Prepend(own.TypeParameter).OfType<RegularTypeParameterTypeParameterNode>().Any(parameter => parameter.Name.Lexeme == slot))
            || AdmitsOwned(method.Constraints, slot);
    }

    private static bool Copies(SyntaxNode member, string slot, Func<string, int, IMistType?> definition)
    {
        return Descendants(member).Any(node => node switch
        {
            NamedSingleTypeRefSingleTypeRefNode { TypeArgs: { } arguments } named => closes(named.Name, arguments),
            BaseTypeRefNode { TypeArgs: { } arguments } named => closes(named.Name, arguments),
            ObjectCreationExpressionPrimaryNode { TypeArgs: { } arguments } created => closes(created.Type, arguments),
            GenericTypeMemberAccessExpressionPrimaryNode { TypeArgs: { } arguments } access => closes(access.Type, arguments),
            ResultlessFunctionTypeNode function => Descendants(function).Any(part => IsSlot(part, slot)),
            IsExpressionRelationalNode test => BindsElement(test, slot),
            _ => false,
        });

        bool closes(QualifiedIdentifierNode name, TypeArgumentListNode written)
        {
            var arguments = written.TypeArguments.Prepend(written.TypeArgument).ToList();
            var ordinals = Enumerable.Range(0, arguments.Count).Where(ordinal => Descendants(arguments[ordinal]).Any(part => IsSlot(part, slot))).ToList();
            return ordinals.Count > 0 && definition(Name(name), arguments.Count) switch
            {
                TypeAlias or Newtype => false,
                MemberType declared when declared.FullyQualifiedName is var known && (known == WellKnownTypes.Array.FullyQualifiedName || known == WellKnownTypes.Span.FullyQualifiedName) => false,
                MemberType declared => ordinals.Exists(ordinal => declared.TypeParametersList.ElementAtOrDefault(ordinal) is not { } parameter || !AdmitsOwned(parameter, ordinal, declared)),
                _ => true,
            };
        }
    }

    private static bool AdmitsOwned(TypeParameter parameter, int ordinal, MemberType declaration)
    {
        return (declaration is ClassType { DisciplineSlot: { } slot } && slot.Ordinal == ordinal)
            || parameter.ConstraintsList.Exists(constraint => constraint.Kind is TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine)
            || (declaration.DeclarationNode is BodyTypeTypeDeclarationNode body && AdmitsOwned(body.TypeBody.Constraints, parameter.Name));
    }

    private static bool AdmitsOwned(ImmutableArray<WhereClauseNode> constraints, string parameter)
    {
        return Bounds(constraints, parameter).Any(constraint => constraint is OwnedConstraintConstraintNode or LinearConstraintConstraintNode or AffineConstraintConstraintNode);
    }

    private static IEnumerable<ConstraintNode> Bounds(ImmutableArray<WhereClauseNode> constraints, string parameter)
    {
        return constraints.IsDefaultOrEmpty ? [] : constraints.OfType<GenericConstraintClauseWhereClauseNode>().Where(clause => clause.Name.Lexeme == parameter)
            .SelectMany(clause => clause.Constraints.Constraints.Prepend(clause.Constraints.Constraint));
    }

    private static bool ReturnsOrdinaryArray(MethodDeclarationNode method, string slot)
    {
        return method is { ReturnOwnership: null, Loan: null }
            && method.ReturnType.Children().ToList() is [NamedSingleTypeRefSingleTypeRefNode { Optional: null } result]
            && (result.ArrayRank is not null || Name(result.Name) == "Array") && Descendants(result).Any(part => IsSlot(part, slot));
    }

    private static bool BindsElement(IsExpressionRelationalNode test, string slot)
    {
        return Descendants(test.Pattern).OfType<TypePatternPrimaryPatternNode>().Any(pattern => pattern.Type.Children().ToList() is [var tested] && IsSlot(tested, slot))
            && Descendants(test.Left).OfType<PostfixNode>().FirstOrDefault() is
            { Target: ThisExpressionPrimaryNode or IdentifierExpressionPrimaryNode, Suffix: [.., IndexSuffixPostfixSuffixNode] };
    }

    private static bool IsSlot(SyntaxNode node, string slot)
    {
        return node is NamedSingleTypeRefSingleTypeRefNode { TypeArgs: null } named && Name(named.Name) == slot;
    }

    private static string Name(QualifiedIdentifierNode name)
    {
        return QualifiedNameHelper.Build(name).Split('.')[^1];
    }

    private static int Count(ParameterListNode? parameters)
    {
        return parameters?.Children().Count() ?? 0;
    }

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        return node.Children().SelectMany(Descendants).Prepend(node);
    }
}