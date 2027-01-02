using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

internal interface IReceiverClauseSteps
{
    ParameterNode? DeclarationOf(IParameter parameter);
    bool IsFlattened(IParameter parameter);
    bool IsOwned(IConcreteType definition);
    void Retain(IParameter parameter, OwnershipKind mode);
    void BindContext(ContextWithClauseWithClauseNode clause);
    void RefuseProjection(WithClauseNode clause);
    void RefuseCapture(WithClauseNode clause, string name);
    void RefuseTier(WithClauseNode clause, string remedy);
    void Unrecognized(WithClauseNode clause);
}

internal sealed class ReceiverClauses
{
    private readonly bool isSynchronousInstance;
    private readonly ImmutableArray<WithClauseNode> clauses;
    private readonly IReadOnlyList<IParameter> parameters;
    private readonly IGenericDeclaration host;
    private readonly IReceiverClauseSteps steps;
    private readonly ITypeReading reading;

    private ReceiverClauses(
        bool isSynchronousInstance, ImmutableArray<WithClauseNode> clauses, IReadOnlyList<IParameter> parameters, IGenericDeclaration host,
        IReceiverClauseSteps steps, ITypeReading reading)
    {
        this.isSynchronousInstance = isSynchronousInstance;
        this.clauses = clauses;
        this.parameters = parameters;
        this.host = host;
        this.steps = steps;
        this.reading = reading;
    }

    public static ThisTier? Bind(
        SyntaxNode node, ImmutableArray<WithClauseNode> clauses, MemberModifiers modifiers, IReadOnlyList<IParameter> parameters,
        IGenericDeclaration host, IReceiverClauseSteps steps, ITypeReading reading)
    {
        if(clauses.IsDefaultOrEmpty)
        {
            return null;
        }

        var isSynchronousInstance = (node is MethodDeclarationNode || node is ConstructorDeclarationNode)
            && !modifiers.IsStatic && !modifiers.IsAsync;
        return new ReceiverClauses(isSynchronousInstance, clauses, parameters, host, steps, reading).Process();
    }

    public static string TierRemedy(IGenericDeclaration host, IReceiverClauseSteps steps, ITypeReading reading)
    {
        IMistType? receiver = null;
        if(host is IExtensionBlock block)
        {
            receiver = reading.ReceiverTypeOf(block);
        }
        else if(host is IMemberType owner)
        {
            receiver = owner;
        }

        if(receiver is IConstructedType constructed)
        {
            receiver = constructed.Definition;
        }

        if(receiver is IConcreteType concrete && steps.IsOwned(concrete))
        {
            return "write 'with owned', 'with borrowed', 'with frozen' or 'with readonly ref', or remove the clause";
        }

        return "on a type that is not owned remove the clause, or write 'with readonly ref' for a member that only reads 'this'";
    }

    private ThisTier? Process()
    {
        ThisTier? tier = null;
        foreach(var clause in clauses)
        {
            if(clause is ThisTierWithClauseWithClauseNode written)
            {
                tier = TierOf(written.Tier);
                if(tier is null)
                {
                    steps.RefuseTier(written, TierRemedy(host, steps, reading));
                }
            }
            else if(clause is ContextWithClauseWithClauseNode context)
            {
                steps.BindContext(context);
            }
            else if(clause is ProjectedCaptureClauseWithClauseNode projected)
            {
                Project(projected);
            }
            else if(clause is LiveCaptureClauseWithClauseNode live)
            {
                Capture(live, live.Parameter.Lexeme, OwnershipKind.ReadonlyRef);
            }
            else if(clause is ReceiverCaptureClauseWithClauseNode capture)
            {
                Capture(capture, capture.Parameter.Lexeme, ModeOf(capture.CaptureKind.Lexeme));
            }
            else
            {
                steps.Unrecognized(clause);
            }
        }

        return tier;
    }

    private void Project(ProjectedCaptureClauseWithClauseNode clause)
    {
        if(isSynchronousInstance && host is IClassType owner && Named(clause.Parameter.Lexeme) is IParameter input
            && input.Type is ITypeParameter slot && !input.IsRetainedByReceiver && !steps.IsFlattened(input)
            && IsWrittenBare(input) && ReferenceEquals(slot.DeclaringType, owner)
            && reading.ProjectedOwnershipOf(slot) is OwnershipKind mode && ProjectionsOf(input.Name) == 1)
        {
            steps.Retain(input, mode);
        }
        else
        {
            steps.RefuseProjection(clause);
        }
    }

    private void Capture(WithClauseNode clause, string name, OwnershipKind mode)
    {
        if(isSynchronousInstance && host is IMemberType && Named(name) is IParameter input
            && !input.IsRetainedByReceiver && !steps.IsFlattened(input) && Lends(input.Modifier, mode))
        {
            steps.Retain(input, mode);
        }
        else
        {
            steps.RefuseCapture(clause, name);
        }
    }

    private IParameter? Named(string name)
    {
        foreach(var parameter in parameters)
        {
            if(parameter.Name == name)
            {
                return parameter;
            }
        }

        return null;
    }

    private bool IsWrittenBare(IParameter input)
    {
        return steps.DeclarationOf(input) is ParameterNode written
            && written.OwnershipSpecifier is null && written.RefModifier is null && written.Modifier is null;
    }

    private int ProjectionsOf(string name)
    {
        var count = 0;
        foreach(var clause in clauses)
        {
            if(clause is ProjectedCaptureClauseWithClauseNode projected && projected.Parameter.Lexeme == name)
            {
                count++;
            }
        }

        return count;
    }

    private static bool Lends(ParameterModifier written, OwnershipKind mode)
    {
        if(written.IsRef)
        {
            return written.IsReadonly && written.Ownership == OwnershipKind.Unrestricted && mode == OwnershipKind.ReadonlyRef;
        }

        if(mode == OwnershipKind.Borrowed)
        {
            return written.Ownership == OwnershipKind.Borrowed;
        }

        return (mode == OwnershipKind.Frozen || mode == OwnershipKind.ReadonlyRef)
            && (written.Ownership == OwnershipKind.Borrowed || written.Ownership == OwnershipKind.Frozen);
    }

    private static OwnershipKind ModeOf(string written)
    {
        if(written == "borrow")
        {
            return OwnershipKind.Borrowed;
        }

        if(written == "frozen")
        {
            return OwnershipKind.Frozen;
        }

        return OwnershipKind.Unrestricted;
    }

    private static ThisTier? TierOf(OwnershipSpecifierNode written)
    {
        if(written is OwnedSpecifierOwnershipSpecifierNode)
        {
            return ThisTier.Owned;
        }

        if(written is BorrowedSpecifierOwnershipSpecifierNode)
        {
            return ThisTier.Borrowed;
        }

        if(written is FrozenSpecifierOwnershipSpecifierNode)
        {
            return ThisTier.Frozen;
        }

        if(written is ReadonlyRefSpecifierOwnershipSpecifierNode)
        {
            return ThisTier.ReadonlyRef;
        }

        return null;
    }
}