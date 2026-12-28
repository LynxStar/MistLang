using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed partial class MemberBody
{
    public object? SetterFor { get; private init; }

    public LocalVariable? SetterValue { get; private init; }

    public static bool ReplacesStorage(Property property, IMistType owner)
    {
        return property.Setter is { IsAuto: true } && ProgramFacts.OwesRelease(ProgramFacts.StorageType(owner, property));
    }

    public bool External { get; private init; }

    public bool Automatic { get; private init; }

    public static bool Supports(Indexer indexer)
    {
        return indexer is { Modifiers.IsStatic: false, DeclaringType: ClassType or StructType or AbstractType }
            && (indexer.ParametersList.Count == 1 || indexer.ParametersList.Exists(parameter => parameter.IsFlattened));
    }

    public static MethodKey Index(Indexer indexer, IMistType owner)
    {
        if(!Supports(indexer) || indexer.Getter is not { } getter)
        {
            throw new UnsupportedConstructException("indexer without a standalone getter");
        }

        return Accessor(indexer, getter, owner, null);
    }

    public static MethodKey Getter(Property property, IMistType owner)
    {
        return Accessor(property, property.Getter ?? throw new UnsupportedConstructException($"missing getter for {property.Name}"), owner, null);
    }

    public static MethodKey Setter(object member, IMistType owner, IMistType unit)
    {
        var setter = member is Property property ? property.Setter : ((Indexer)member).Setter;
        return Accessor(member, setter ?? throw new UnsupportedConstructException("missing setter"), owner, unit);
    }

    public static IEnumerable<MethodKey> Accessors(object member, IMistType owner, IMistType? unit)
    {
        var (getter, setter) = member is Property property ? (property.Getter, property.Setter)
            : (((Indexer)member).Getter, ((Indexer)member).Setter);
        if(getter is not null)
        {
            yield return Accessor(member, getter, owner, null);
        }

        if(setter is not null)
        {
            yield return Setter(member, owner, unit ?? throw new UnsupportedConstructException("setter without the unit type"));
        }
    }

    private static MethodKey Accessor(object member, PropertyAccessor accessor, IMistType owner, IMistType? unit)
    {
        var indexer = member as Indexer;
        var (name, type, modifiers, declaring, supplied) = member is Property property
            ? (property.Name, property.Type, property.Modifiers, property.DeclaringType, property.IsSupplied)
            : ("Item", indexer!.Type, indexer.Modifiers, indexer.DeclaringType, indexer.IsSupplied);
        var setter = unit is not null;
        var parameters = indexer?.ParametersList ?? [];
        if(setter)
        {
            parameters = [.. parameters, new Parameter("value", type)];
        }

        var external = supplied || declaring?.Assembly.Kind == MistAssemblyKind.Ambient;
        var automatic = accessor.IsAuto && member is Property && declaring is ConcreteType && !external;
        var body = accessor.Body;
        var input = accessor.ValueParameter;
        if(automatic && setter && member is Property stored && ReplacesStorage(stored, owner))
        {
            automatic = false;
            var node = stored.DeclarationNode ?? new BlockNode();
            input = new LocalVariable("value", type);
            var write = new AssignmentExpression(node, new BackingFieldReferenceExpression(node, stored), new LocalReferenceExpression(node, input), type);
            body = new Block(new BlockNode()) { Statements = [new ExpressionStatement(write)] };
        }

        if(body is null && !automatic && !external
            && (declaring is not AbstractType || accessor.ExpressionBody is not null))
        {
            body = setter && accessor.ExpressionBody is { } value
                ? new Block(new BlockNode()) { Statements = [new ExpressionStatement(value)] }
                : Returning(accessor.ExpressionBody, type, name, modifiers.IsRef);
        }

        var method = new MemberBody(setter ? accessor : member, setter ? $"Set_{name}" : indexer is null ? name : "GetItem",
            unit ?? type, modifiers, parameters)
        {
            DeclaringType = declaring,
            DeclaringBlock = (member as Property)?.DeclaringBlock,
            SetterFor = setter ? member : null,
            SetterValue = input,
            Automatic = automatic,
            External = external,
            Body = body,
        };
        return new MethodKey(method, TypeClasses.Unaliased(owner), []);
    }
}