using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// Readonly describes the selected callee, not argument callbacks, ref writes or type initializers;
/// those can invalidate field facts independently. <see cref="ReadonlyInference"/> supplies the promise
/// only for local bodies; abstract instance dispatch and external bodies need declared readonly.
/// Reads judge the getter and writes the setter. A bodyless accessor needs declared readonly, auto storage
/// or intrinsic status: a CLR getter may run supplied code. Delegate calls and creation keep no facts.
/// </summary>
internal sealed class FieldEffects(FlowGraphs flowGraphs, ConstructorSignatures? constructors = null)
{
    private readonly ReadonlyInference inference = new(flowGraphs, constructors: constructors);

    public bool MayWrite(object node)
    {
        return Writes(node, handed: true);
    }

    public bool MayWriteUnhanded(object node)
    {
        return Writes(node, handed: false);
    }

    private bool Writes(object node, bool handed)
    {
        return node switch
        {
            InvocationExpression call => !Keeps(call, call.Method, call.Arguments, call.Parameters, handed),
            BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } called } binary => !Keeps(binary, called, [binary.Left, binary.Right], called.ParametersList, handed),
            UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } called } unary => !Keeps(unary, called, [unary.Operand], called.ParametersList, handed),
            CastExpression { Operator: { Modifiers.IsIntrinsic: false } called } cast => !Keeps(cast, called, [cast.Operand], called.ParametersList, handed),
            ImplicitConversionExpression { Operator: { Modifiers.IsIntrinsic: false } called } conversion =>
                !Keeps(conversion, called, [conversion.Operand], called.ParametersList, handed),
            NewExpression => true,
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry =>
                !(add.SourceDeclaration ?? add).Modifiers.IsReadonly
                || !ArgumentKeepsFields(entry.Value, add.ParametersList.ElementAtOrDefault(ValuePack.SlotOf(add.ParametersList, 1, 0)), handed),
            ObjectInitializerAssignment { IsTargetFailed: false, Member: PropertyResult { Property: { Setter: { } setter } property } } =>
                !ReadonlyInference.Declared(setter, property.Modifiers).IsReadonly
                && (property.DeclaringType is AbstractType || (!setter.IsAuto && !property.Modifiers.IsIntrinsic)),
            AssignmentExpression { Target: MemberAccessExpression { Member: PropertyResult { Property: var property } } } => !Keeps(property.Setter, property, property.Modifiers, property.DeclaringType),
            AssignmentExpression { Target: PropertyReferenceExpression { Property: var property } } => !Keeps(property.Setter, property, property.Modifiers, property.DeclaringType),
            AssignmentExpression { Target: ExtensionPropertyAccessExpression { Property: var property } } => !Keeps(property.Setter, property, property.Modifiers, property.DeclaringType),
            AssignmentExpression { Target: IndexExpression { Indexer: { } indexer } } => !Keeps(indexer.Setter, indexer, indexer.Modifiers, indexer.DeclaringType),
            AssignmentExpression => false,
            CompoundAssignmentExpression compound => Writes(flowGraphs.Compounds.LongForm(compound), handed)
                || Writes(flowGraphs.Compounds.LongForm(compound).Value, handed) || Writes(compound.Target, handed),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => !Keeps(property.Getter, property, property.Modifiers, property.DeclaringType),
            PropertyReferenceExpression { Property: var property } => !Keeps(property.Getter, property, property.Modifiers, property.DeclaringType),
            ExtensionPropertyAccessExpression { Property: var property } => !Keeps(property.Getter, property, property.Modifiers, property.DeclaringType),
            IndexExpression { Indexer: { } indexer } => !Keeps(indexer.Getter, indexer, indexer.Modifiers, indexer.DeclaringType),
            _ => false,
        };
    }

    private bool Keeps(Expression node, Method? selected, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, bool handed)
    {
        if(selected is null)
        {
            return false;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            var parameter = parameters is not null && i < parameters.Count ? parameters[i] : null;

            if(!ArgumentKeepsFields(arguments[i], parameter, handed))
            {
                return false;
            }
        }

        if(TypeInitializer.TriggeredBy(node).Any(trigger => new TypeInitializer(trigger.Type).Initializers().Any()))
        {
            return false;
        }

        return Keeps(selected);
    }

    public bool KeepsReceiver(object member)
    {
        return member switch
        {
            Method method => Keeps(method),
            Property property => Keeps(property.Getter, property, property.Modifiers, property.DeclaringType),
            Indexer indexer => Keeps(indexer.Getter, indexer, indexer.Modifiers, indexer.DeclaringType),
            _ => false,
        };
    }

    private bool Keeps(Method selected)
    {
        var method = selected.SourceDeclaration ?? selected;

        return method.Modifiers.IsReadonly || method is CastOperator { CopiesClone: true }
            || (method is not { DeclaringType: AbstractType, Modifiers.IsStatic: false } && method.Body is not null && inference.IsReadonly(method));
    }

    private static bool ArgumentKeepsFields(Expression argument, Parameter? parameter, bool handed)
    {
        return parameter is not null && (!handed || parameter.Modifier is { IsRef: false, Direction: ByRefDirection.None })
            && argument.Type is not IFunctionType { IsPure: false };
    }

    private bool Keeps(PropertyAccessor? accessor, object member, MemberModifiers owner, MemberType? declaring)
    {
        if(accessor is null || ReadonlyInference.Declared(accessor, owner).IsReadonly)
        {
            return true;
        }

        if(declaring is AbstractType)
        {
            return false;
        }

        if(accessor.IsAuto || (accessor.Body is null && accessor.ExpressionBody is null))
        {
            return accessor.IsAuto || owner.IsIntrinsic;
        }

        return (member, ReferenceEquals(accessor, Getter(member))) switch
        {
            (Property property, true) => inference.IsReadonlyGetter(property),
            (Indexer indexer, true) => inference.IsReadonlyGetter(indexer),
            _ => inference.IsReadonlySetter(accessor),
        };
    }

    private static PropertyAccessor? Getter(object member)
    {
        return member switch
        {
            Property property => property.Getter,
            Indexer indexer => indexer.Getter,
            _ => null,
        };
    }
}