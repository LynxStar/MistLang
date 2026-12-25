using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
        var entered = new StaticDefaults();
        foreach(var type in SourceTypes.Of(model).OfType<ConcreteType>())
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
        return !RefinementClosings.StorageNeedsValue(type) && StorageDefaults.Fills(type) && !DeclaredZero.Holds(Stored(type));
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

    private static DefaultExpression? Of(IMistType type, SyntaxNode? node)
    {
        return node is not null && Needs(type) ? new DefaultExpression(node, Stored(type)) : null;
    }

    private static IMistType Stored(IMistType type)
    {
        return Requirement.Unrefined(type);
    }
}