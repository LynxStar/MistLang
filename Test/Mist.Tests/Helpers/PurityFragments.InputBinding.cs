using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public static Expression? BoundCondition()
    {
        var bound = new BindingFragments();
        var flag = HandBuiltModel.Struct("Flag");
        _ = HandBuiltModel.Conversion(flag, flag, bound.Built.Type("Boolean"));
        bound.Register(flag);
        _ = bound.Local("f", flag);
        var node = BindingFragments.At<IfStatementNode>();
        node.Condition = BindingFragments.Expression(BindingFragments.Identifier("f"));
        node.ThenBranch = BindingFragments.At<BlockNode>();
        var statement = new IfStatementStatementNode { IfStatement = node };
        return (StatementBinder.BindStatement(statement, bound.Binding, bound.Builder) as IfStatement)?.Condition;
    }

    public static Expression? BoundArraySize()
    {
        var bound = new BindingFragments();
        var meters = HandBuiltModel.Struct("Meters");
        _ = HandBuiltModel.Conversion(meters, meters, bound.Built.Type("Int32"));
        bound.Register(meters);
        _ = bound.Local("m", meters);
        var node = BindingFragments.At<ArrayCreationExpressionPrimaryNode>();
        node.Type = new PrimitiveElementTypeRefElementTypeRefNode { PrimitiveType = new IntTypePrimitiveTypeNode() };
        node.Size = BindingFragments.Expression(BindingFragments.Identifier("m"));
        return (ExpressionBinder.BindPrimary(node, bound.Binding, bound.Builder) as ArrayCreationExpression)?.Size;
    }

    public static Expression? BoundVariantPattern()
    {
        var bound = new BindingFragments();
        var tier = HandBuiltModel.Enum("Tier", bound.Built.Type("Int32"));
        tier.MembersList.Add(new EnumMember("Gold", false, null));
        bound.Register(tier);
        var named = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token("Tier"), IDENTIFIERs = [BindingFragments.Token("Gold")] };
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = new TypeReferenceNode { First = new NamedSingleTypeRefSingleTypeRefNode { Name = named } };
        var pattern = new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
        return (PatternBinder.Bind(pattern, tier, bound.Binding, bound.Builder) as ComparisonPattern)?.Bound;
    }

    public IReadOnlyList<Indexer> IndexersOfAConstrainedTypeParameter()
    {
        var slots = Contract("ISlots");
        slots.IndexersList.Add(new Indexer(Integer, [new Parameter("i", Integer)], Public) { DeclaringType = slots, Getter = new PropertyAccessor() });
        var parameter = new TypeParameter("T", 0, probe.Scope, probe);
        parameter.ConstraintsList.Add(new TypeConstraint(slots));
        return Indexability.Indexers(parameter);
    }
}