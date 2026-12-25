using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Keep one expression per implied initializer so planning and emission agree on node identity
/// without changing the source model.
/// </summary>
internal sealed class StaticDefaults : IDisposable
{
    [ThreadStatic]
    private static StaticDefaults? current;

    private readonly StaticDefaults? previous = current;
    private readonly Dictionary<object, SourceRoot> implied = new(ReferenceEqualityComparer.Instance);

    public static StaticDefaults Enter(ProgramModelClass model)
    {
        return Enter(SourceTypes.Of(model).OfType<ConcreteType>());
    }

    public static StaticDefaults Enter(IEnumerable<ConcreteType> types)
    {
        var entered = new StaticDefaults();
        foreach(var type in types)
        {
            entered.Plan(type);
        }

        current = entered;
        return entered;
    }

    public static bool IsImplied(object member)
    {
        return current?.implied.ContainsKey(member) == true;
    }

    public static bool Needs(IMistType type)
    {
        return HasDefault(type) && !DeclaredZero.Holds(Spread(type)?.Shape ?? Requirement.Unrefined(type));
    }

    private static bool HasDefault(IMistType type)
    {
        return (Requirement.Unrefined(type) as ITupleType ?? Spread(type)?.Shape) is { } tuple
            ? tuple.ElementTypes.All(HasDefault)
            : !RefinementClosings.StorageNeedsValue(type) && StorageDefaults.Fills(type);
    }

    public static Expression? Initializer(Field field)
    {
        return field.Initializer ?? current?.implied.GetValueOrDefault(field)?.Root as Expression;
    }

    public static Expression? Initializer(Property property)
    {
        return property.Initializer ?? current?.implied.GetValueOrDefault(property)?.Root as Expression;
    }

    public static IEnumerable<SourceRoot> Bodies(ProgramModelClass model)
    {
        var written = SourceBodies.Of(model);
        return current is null ? written : written.Concat(current.implied.Values);
    }

    public void Dispose()
    {
        current = previous;
    }

    private void Plan(ConcreteType type)
    {
        foreach(var field in type.FieldsList)
        {
            if(field is { Modifiers: { IsStatic: true, IsIntrinsic: false }, Initializer: null } && Of(field.Type, field.DeclarationNode ?? type.DeclarationNode) is { } value)
            {
                implied.Add(field, new SourceRoot(value, type, type.Assembly, field));
            }
        }

        foreach(var property in type.PropertiesList)
        {
            if(property is { Modifiers: { IsStatic: true, IsIntrinsic: false }, HasBackingStorage: true, Initializer: null }
                && Of(property.Type, property.DeclarationNode ?? type.DeclarationNode) is { } value)
            {
                implied.Add(property, new SourceRoot(value, type, type.Assembly, property));
            }
        }
    }

    private static Expression? Of(IMistType type, SyntaxNode? node)
    {
        return node is not null && Needs(type) ? Value(type, node) : null;
    }

    private static Expression Value(IMistType type, SyntaxNode node)
    {
        var stored = Requirement.Unrefined(type);
        if(Spread(stored) is var (conversion, shape))
        {
            return new CastExpression(node, Value(shape, node), stored, [new ConversionFunction(conversion, shape, stored)], stored);
        }

        return stored is ITupleType { ElementTypes: var elements }
            ? new TupleLiteralExpression(node, [.. elements.Select(element => Value(element, node))], new string?[elements.Count], stored)
            : new DefaultExpression(node, stored);
    }

    private static (CastOperator Conversion, ITupleType Shape)? Spread(IMistType type)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition: TupleNewtype { Shape: { } shape } newtype } closing && shape.ElementTypes.Any(element => element is SpreadType)
            && newtype.CastOperatorsList.Find(conversion => !conversion.IsImplicit) is { } entry
            && TypeSubstitution.ForReceiver(closing).Apply(shape, interner: null) is ITupleType closed
            ? (entry, closed) : null;
    }
}