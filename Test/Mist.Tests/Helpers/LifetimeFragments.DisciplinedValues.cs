using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class LifetimeFragments
{
    public static Expression Converted(Expression value, string conversion)
    {
        return conversion switch
        {
            "as" => new AsExpression(HandBuiltModel.Node(), value, value.Type, AsConversionKind.Identity, null, value.Type),
            "cast" => new CastExpression(HandBuiltModel.Node(), value, value.Type, [], value.Type),
            "implicit" => new ImplicitConversionExpression(HandBuiltModel.Node(), value, value.Type, []),
            _ => throw new ArgumentOutOfRangeException(nameof(conversion)),
        };
    }

    public Expression Selected(string selection, Expression first, Expression second)
    {
        return selection switch
        {
            "switch" => new SwitchExpression(HandBuiltModel.Node(), Condition(), [arm(first, Condition()), arm(second, null)], first.Type),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), first, second, first.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(selection)),
        };

        static SwitchArm arm(Expression result, Expression? guard)
        {
            return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), result.Type, null), guard, result);
        }
    }

    public IMistType DisciplinedValue(string shape, SubstructuralDiscipline discipline)
    {
        ConcreteType definition = shape == "class" ? HandBuiltModel.Class("Value") : HandBuiltModel.Struct("Value");
        definition.Modifiers = new MemberModifiers { Discipline = discipline, IsRef = shape == "ref-struct" };
        definition.MethodsList.Add(new Method("Drop", Void, [], default) { DeclaringType = definition });
        definition.FieldsList.Add(new Field("Count", Int32, OwnershipKind.Unrestricted, default) { DeclaringType = definition });

        if(shape == "constructed-struct")
        {
            definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        }

        return shape == "constructed-struct" ? new ConstructedType(definition, [Int32]) : definition;
    }

    public IReadOnlyList<Diagnostic> AnalyzeMoves(Block body, LocalVariable? self = null)
    {
        var diagnostics = new DiagnosticBag();
        var context = Model.Context(new OwnershipAnalyzer(), diagnostics, body);
        var declarations = PatternBindings.Homes(body);
        foreach(var block in BodyWalker.DescendantsAndSelf(body).OfType<Block>())
        {
            foreach(var declaration in block.Statements.OfType<LocalDeclarationStatement>())
            {
                declarations[declaration.Local] = block;
            }
        }

        var parents = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var parent in BodyWalker.DescendantsAndSelf(body))
        {
            foreach(var child in BodyWalker.ChildrenOf(parent))
            {
                parents[child] = parent;
            }
        }

        new OwnershipFlow(context, new ThisTiers(), declarations, WithScopes.Of(body, self), parents, owning: null, self: self)
            .Judge(FlowGraphBuilder.Build(body), OwnershipFlow.Nothing);
        return diagnostics.ToImmutableArray();
    }

    public static NewExpression Fresh(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    public MemberAccessExpression Count(LocalVariable local, int offset = 37)
    {
        var definition = (ConcreteType)(local.Type is ConstructedType constructed ? constructed.Definition : local.Type);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
        var field = definition.FieldsList.Single(field => field.Name == "Count");
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, Int32, member: new FieldResult(field, definition, []));
    }

    public Statement MoveValue(string operation, LocalVariable source, LocalVariable destination)
    {
        var value = Ref(source);
        switch(operation)
        {
            case "initialize":
                return Declare(destination, value);
            case "assign":
                return Run(Assign(destination, value));
            case "owned-argument":
                return Run(Call(new Method("Take", Void, [Tiered("value", source.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = Sink }, value));
            case "owned-receiver":
                var consume = new Method("Consume", Void, [], default) { DeclaredThisTier = ThisTier.Owned };
                return Run(new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), value, consume.Name, Void), [], Void, consume, []));
            case "owned-field":
                return Run(Store(new Field("Kept", source.Type, OwnershipKind.Owned, default) { DeclaringType = Holder }, value));
            case "return":
                return Return(value);
            case "drop":
                return Run(Drop(source));
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }
}