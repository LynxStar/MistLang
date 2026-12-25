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
/// The default a static without an initializer starts with, lent to the model as its initializer while the program is
/// emitted, so every pass that plans witnesses, copies or registrations sees it as it sees a written one. It is emitted
/// ahead of the written initializers, which may read or assign the static. Storage C# already zeroes to the default
/// gets none, and neither does a type without a default.
/// </summary>
internal sealed class StaticDefaults : IDisposable
{
    [ThreadStatic]
    private static StaticDefaults? current;

    private readonly HashSet<object> implied = new(ReferenceEqualityComparer.Instance);

    public static StaticDefaults Enter(ProgramModelClass model)
    {
        return Enter(SourceTypes.Of(model).OfType<ConcreteType>());
    }

    public static StaticDefaults Enter(IEnumerable<ConcreteType> types)
    {
        var entered = new StaticDefaults();
        foreach(var type in types)
        {
            entered.Lend(type);
        }

        current = entered;
        return entered;
    }

    public static bool IsImplied(object member)
    {
        return current?.implied.Contains(member) == true;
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

    public void Dispose()
    {
        foreach(var member in implied)
        {
            if(member is Field field)
            {
                field.Initializer = null;
            }
            else if(member is Property property)
            {
                property.Initializer = null;
            }
        }

        current = null;
    }

    private void Lend(ConcreteType type)
    {
        foreach(var field in type.FieldsList)
        {
            if(field is { Modifiers: { IsStatic: true, IsIntrinsic: false }, Initializer: null } && Of(field.Type, field.DeclarationNode ?? type.DeclarationNode) is { } value)
            {
                field.Initializer = value;
                _ = implied.Add(field);
            }
        }

        foreach(var property in type.PropertiesList)
        {
            if(property is { Modifiers: { IsStatic: true, IsIntrinsic: false }, HasBackingStorage: true, Initializer: null }
                && Of(property.Type, property.DeclarationNode ?? type.DeclarationNode) is { } value)
            {
                property.Initializer = value;
                _ = implied.Add(property);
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