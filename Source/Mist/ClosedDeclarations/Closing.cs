using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ClosedDeclarations;

internal sealed class Closing(NodeCopies nodes, Family family, IReadOnlyList<IMistType> arguments, string name)
{
    private readonly Dictionary<object, object> copies = new(ReferenceEqualityComparer.Instance);
    private readonly TypeSubstitution substitution = TypeSubstitution.ForParameters(family.Definition.TypeParametersList, arguments);
    private readonly TypeInterner interner = new();

    public IReadOnlyList<IMistType> Arguments => arguments;
    public object Declaration => copies[family.Definition];

    public bool TryMember(object source, out object replacement)
    {
        return copies.TryGetValue(source, out replacement!);
    }

    public void Build()
    {
        if(arguments.Any(arg => arg.FullyQualifiedName == "Standard.Void"))
        {
            throw new NotSupportedException("unit argument");
        }

        switch(family.Definition)
        {
            case ConcreteType type:
                if(type.CloneSource is not null
                    || type is ClassType { DisciplineSlot: not null } or ClassType { ProjectionSource: not null })
                {
                    throw new NotSupportedException("clone or projection");
                }

                if(type.IndexersList.Count + type.OperatorsList.Count + type.CastOperatorsList.Count > 0 || type.DefaultBlock is not null
                    || type.PackedRegions.Count > 0 || type.Assembly.Kind == MistAssemblyKind.Standard)
                {
                    throw new NotSupportedException("special type shape");
                }

                break;

            case Method method when method.DeclaringType is ConcreteType owner:
                if(method.TypeParametersList.SelectMany(slot => slot.ConstraintsList).Any(constraint => constraint is TypeConstraint { ConstraintType: ConstructedType }))
                {
                    throw new NotSupportedException("constructed constraint");
                }

                if(owner.MethodsList.Exists(sibling => sibling.TypeParametersList.Exists(slot => slot.IsPack)))
                {
                    throw new NotSupportedException("pack on same host");
                }

                if(owner.CloneSource is not null || owner.BaseType is not null || owner.BaseAbstractTypes.Any(b => b != owner.DerivedCloneConformance)
                    || owner.ConformancesList.Count > 0 || owner.Assembly.Kind == MistAssemblyKind.Standard || method.ImplementedClosing is not null)
                {
                    throw new NotSupportedException("method host contract");
                }

                break;
        }

        _ = Visit(family.Definition);
    }

    private object Visit(object source)
    {
        if(copies.TryGetValue(source, out var found))
        {
            return found;
        }

        if(!ReferenceEquals(source, family.Definition))
        {
            switch(source)
            {
                case ConstructedType self when ReferenceEquals(self.Definition, family.Definition):
                    if(!self.TypeArguments.SequenceEqual(family.Definition.TypeParametersList))
                    {
                        throw new NotSupportedException("different self closing");
                    }

                    return Declaration;
                case IMistType type:
                    return CloseType(type);
                case Method method when !Owns(method.DeclaringType):
                case Field field when !Owns(field.DeclaringType):
                case Property property when !Owns(property.DeclaringType):
                    return source;
                case LocalFunctionStatement or LambdaExpression or ContextBinding or SlotCapture:
                    throw new NotSupportedException("local function, capture or context");
                case SwitchExpression { Scrutinee.Type: TypeParameter } or IsPatternExpression { Scrutinee.Type: TypeParameter }:
                    throw new NotSupportedException("pattern on parameter");
                case NewExpression { Type: TypeParameter }:
                    throw new NotSupportedException("construction through parameter");
                case InvocationExpression { Method.TypeParametersList.Count: > 0 }:
                    throw new NotSupportedException("nested generic call");
                case Scope scope:
                    return CopyScope(scope);
            }
        }

        if(!NodeCopies.IsNode(source))
        {
            return source;
        }

        var copy = NodeCopies.Copy(source);
        copies.Add(source, copy);
        foreach(var field in nodes.Fields(source))
        {
            if(field.GetValue(source) is not { } value)
            {
                continue;
            }

            if(value is List<TypeParameter> { Count: > 0 })
            {
                if(ReferenceEquals(source, family.Definition))
                {
                    field.SetValue(copy, new List<TypeParameter>());
                    continue;
                }

                throw new NotSupportedException("conditional member");
            }

            var replacement = NodeCopies.Map(value, Visit);
            if(!ReferenceEquals(replacement, value))
            {
                if(!field.FieldType.IsInstanceOfType(replacement))
                {
                    throw new NotSupportedException("slot-specific metadata");
                }

                field.SetValue(copy, replacement);
            }
        }

        if(ReferenceEquals(source, family.Definition) || source is Constructor)
        {
            nodes.Set(copy, "Name", name);
        }

        if(copy is ConcreteType result)
        {
            nodes.Set(result, "FullyQualifiedName", result.NamespaceName.Length > 0 ? $"{result.NamespaceName}.{name}" : name);
        }

        return copy;
    }

    private object CopyScope(Scope scope)
    {
        if(scope is not (TypeScope or InitializerScope or MemberScope) || (scope is TypeScope type && !Owns(type.Type)))
        {
            return scope;
        }

        var copy = NodeCopies.Copy(scope);
        copies.Add(scope, copy);
        if(scope.Parent is { } parent)
        {
            nodes.Set(copy, "Parent", Visit(parent));
        }

        if(scope is TypeScope)
        {
            nodes.Set(copy, "Type", Declaration);
        }

        if(scope is MemberScope member)
        {
            nodes.Set(copy, "typeParameters", new Dictionary<string, IMistType>());
            nodes.Set(copy, "Parameters", NodeCopies.Map(member.Parameters, Visit));
        }

        return copy;
    }

    private bool Owns(object? owner)
    {
        return ReferenceEquals(owner, family.Definition);
    }

    private IMistType CloseType(IMistType type)
    {
        if(family.Definition is ConcreteType owner && ReferenceEquals(type, owner.DerivedCloneConformance))
        {
            var conformance = (ConstructedType)type;
            return interner.GetOrCreateConstructedType(conformance.Definition, [(IMistType)Declaration]);
        }

        if(type is TypeParameter parameter)
        {
            return substitution.Bindings.TryGetValue(parameter, out var closed) ? closed : throw new NotSupportedException("foreign parameter");
        }

        if(type is ConstructedType && TypeParameterOccurrences.In(type).Overlaps(family.Definition.TypeParametersList))
        {
            throw new NotSupportedException("construction over parameter");
        }

        var result = substitution.Apply(type, interner);
        if(TypeParameterOccurrences.In(result).Count > 0)
        {
            throw new NotSupportedException("open composite");
        }

        return result;
    }
}