using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// Reads one bound body for what it does to type-parameter-typed storage (unknown-type Requirement 9).
/// An assignment to a field, a backing slot or an intrinsic element writes the parameters its target's
/// type mentions. Every other reach into storage goes through a member and is an edge to that member's
/// own classification, substituted the way the site closes its declaring type; a callee with no body to
/// read -- projected, intrinsic, abstract, a function value -- writes whatever parameters its arguments
/// mention, which is the spec's conservative rule and not a judgement about the callee.
/// <para>
/// Walked with the analysis stage's <see cref="BodyWalker"/> rather than a descent of its own, although
/// construction otherwise never reaches into that stage: the table is the one enumeration of the model's
/// node kinds that a test holds complete, and a walker here that forgot a kind would silently miss a
/// write and admit a call that corrupts storage at runtime.
/// </para>
/// </summary>
internal sealed class StorageEffects(ProgramModelClass model)
{
    private readonly TypeInterner interner = model.TypeInterner;

    private readonly StorageAccesses accesses = new(new StorageClosings(model), StorageNodes.Instance);

    public void Collect(object root, MistType? owner, StorageEffect into)
    {
        var collection = new StorageCollection(accesses, StorageNodes.Instance, new Routines(this, owner, into), into);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            collection.Visit(node);
        }
    }

    private void Accessor(
        Property property,
        StorageAccess side,
        ConstructedType? receiver,
        IReadOnlyList<ConstructedType> path,
        IReadOnlyList<IMistType> foreignArguments,
        StorageEffect into)
    {
        accesses.Accessor(property, side == StorageAccess.Write, receiver, path, foreignArguments, into);
    }

    private void Call(InvocationExpression invocation, MistType? owner, StorageEffect into)
    {
        var method = invocation.Method;
        var declaration = method?.SourceDeclaration ?? method;

        if(method is null || declaration?.Body is null)
        {
            Foreign(invocation.Arguments.Select(argument => argument.Type).ToList(), into);
            return;
        }

        var typeArguments = invocation.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };

        if(method.DeclaringBlock is not null || method.ClosedBlock is not null)
        {
            into.Edges.Add(new StorageEdge(declaration, StorageAccess.Read, method.BlockClosing.Extend(TypeSubstitution.ForMethod(declaration, typeArguments))));
        }
        else if(method.DeclaringType is { } declaring)
        {
            var receiverType = ReceiverTypeOf(invocation.Receiver) ?? owner;
            var slotOwner = DefaultAnswers.SlotOwner(method);
            var substitution = ReceiverClosing(invocation, receiverType, declaring, slotOwner is not null);
            into.Edges.Add(new StorageEdge(method, StorageAccess.Read, (substitution ?? TypeSubstitution.Empty).Extend(TypeSubstitution.ForMethod(method, typeArguments))));

            if(slotOwner is not null)
            {
                Default(invocation, method, slotOwner, receiverType, typeArguments, into);
            }
        }

        for(var i = 0; i < method.ParametersList.Count && i < invocation.Arguments.Count; i++)
        {
            if(method.ParametersList[i].Modifier is { IsRef: true } or { Direction: ByRefDirection.Ref or ByRefDirection.Out })
            {
                Direct(invocation.Arguments[i].Type, into);
            }
        }
    }

    private TypeSubstitution? ReceiverClosing(InvocationExpression invocation, IMistType? receiverType, MemberType declaring, bool selectsDefault)
    {
        if(receiverType is null)
        {
            return null;
        }

        return selectsDefault && invocation.ReceiverPath is { Count: > 0 } path
            ? TypeSubstitution.ForPath(Ancestry.Unwrap(receiverType) as ConstructedType, path, interner)
            : Ancestry.SubstitutionTo(receiverType, declaring, interner);
    }

    private void Default(
        InvocationExpression invocation, Method slot, AbstractType slotOwner, IMistType? receiverType, IReadOnlyList<IMistType> typeArguments, StorageEffect into)
    {
        if(receiverType is null || DefaultAnswers.ClassAnswering(receiverType, slotOwner, interner) is not { } answering
            || DefaultAnswers.Reimplementable(answering, slot, invocation.DefaultClosing))
        {
            Foreign(invocation.Arguments.Select(argument => argument.Type).ToList(), into);
            return;
        }

        foreach(var (filler, closing) in DefaultAnswers.Qualified(answering, slot, invocation.DefaultClosing, interner))
        {
            into.Edges.Add(new StorageEdge(filler, StorageAccess.Read, closing.Extend(TypeSubstitution.ForMethod(filler, typeArguments))));
        }
    }

    private void Construction(NewExpression creation, StorageEffect into)
    {
        if(creation.Constructor is { } constructor)
        {
            if(constructor.Body is not null
                && constructor.DeclaringType is { } declaring
                && Ancestry.SubstitutionTo(creation.Type, declaring, interner) is { } substitution)
            {
                into.Edges.Add(new StorageEdge(constructor, StorageAccess.Read, substitution));
            }
            else
            {
                Foreign(creation.Arguments.Select(argument => argument.Type).ToList(), into);
            }
        }
        else
        {
            ConstructionOf(creation.Type, into);
        }

        foreach(var entry in creation.Initializer)
        {
            switch(entry)
            {
                case { Member: FieldResult, TargetType: { } slot }:
                    Direct(slot, into);
                    break;

                case { Member: PropertyResult property }:
                    Accessor(property.Property, StorageAccess.Write, Ancestry.Unwrap(creation.Type) as ConstructedType, property.BaseConstructions, [entry.Value.Type], into);
                    break;

                case { Add: { } add }:
                    if(add.Body is not null && add.DeclaringType is { } adding && Ancestry.SubstitutionTo(creation.Type, adding, interner) is { } closing)
                    {
                        into.Edges.Add(new StorageEdge(add, StorageAccess.Read, closing));
                    }
                    else
                    {
                        Foreign([entry.Value.Type], into);
                    }

                    break;
            }
        }
    }

    public void DefaultOf(IMistType defaulted, StorageEffect into)
    {
        if(Ancestry.Unwrap(defaulted) is TypeParameter parameter)
        {
            _ = into.Defaulted.Add(parameter);
        }
        else if(ImplicitlyConstructed(defaulted) is { } built && Defaultability.IsDefaultable(built))
        {
            Implicit(defaulted, built, into);
        }
    }

    public void ConstructionOf(IMistType constructed, StorageEffect into)
    {
        if(Ancestry.Unwrap(constructed) is TypeParameter parameter)
        {
            _ = into.Constructed.Add(parameter);
        }
        else if(ImplicitlyConstructed(constructed) is { } built)
        {
            var parameterless = built.ConstructorsList.Find(constructor => constructor is { Modifiers.IsStatic: false, ParametersList.Count: 0 });
            Implicit(constructed, built, into, parameterless);
        }
    }

    private void Implicit(IMistType created, ConcreteType built, StorageEffect into, Constructor? constructor = null)
    {
        if(Ancestry.SubstitutionTo(created, built, interner) is { } substitution)
        {
            into.Edges.Add(new StorageEdge((object?)constructor ?? built, StorageAccess.Read, substitution));
        }
    }

    private static ConcreteType? ImplicitlyConstructed(IMistType created)
    {
        var target = Ancestry.Unwrap(created);
        var definition = (target as ConstructedType)?.Definition ?? target;

        if(definition is Newtype { SourceType: { } source })
        {
            target = Ancestry.Unwrap(source);
            definition = (target as ConstructedType)?.Definition ?? target;
        }

        return definition as ConcreteType;
    }

    private void Operator(Method declared, IReadOnlyList<IMistType> operandTypes, StorageEffect into)
    {
        if(declared.Body is null || declared.DeclaringType is not { } declaring)
        {
            Foreign(operandTypes, into);
            return;
        }

        foreach(var operand in operandTypes)
        {
            if(Ancestry.SubstitutionTo(operand, declaring, interner) is { } substitution)
            {
                into.Edges.Add(new StorageEdge(declared, StorageAccess.Read, substitution));
                return;
            }
        }

        into.Edges.Add(new StorageEdge(declared, StorageAccess.Read, TypeSubstitution.Empty));
    }

    private void Enumeration(ForEachStatement loop, StorageEffect into)
    {
        if(loop.GetEnumerator is not { Body: not null, DeclaringType: { } declaring } getEnumerator
            || Ancestry.SubstitutionTo(loop.Collection.Type, declaring, interner) is not { } substitution)
        {
            return;
        }

        into.Edges.Add(new StorageEdge(getEnumerator, StorageAccess.Read, substitution));
        var enumeratorType = substitution.Apply(getEnumerator.ReturnType, interner);

        if(loop.MoveNext is { Body: not null, DeclaringType: { } moving } moveNext
            && Ancestry.SubstitutionTo(enumeratorType, moving, interner) is { } movingSubstitution)
        {
            into.Edges.Add(new StorageEdge(moveNext, StorageAccess.Read, movingSubstitution));
        }

        if(loop.Current is { DeclaringType: { } reading } current
            && Ancestry.SubstitutionTo(enumeratorType, reading, interner) is { } readingSubstitution)
        {
            into.Edges.Add(new StorageEdge(current, StorageAccess.Read, readingSubstitution));
        }
    }

    private IMistType? ReceiverTypeOf(Expression callee)
    {
        return accesses.ReceiverType(callee);
    }

    private static void Direct(IMistType type, IStorageEffect into)
    {
        into.Mention(type);
    }

    private static void Foreign(IReadOnlyList<IMistType> argumentTypes, StorageEffect into)
    {
        StorageAccesses.Foreign(argumentTypes, into);
    }

    private sealed class Routines(StorageEffects effects, MistType? owner, StorageEffect into) : IStorageRoutines
    {
        public void Call(IFailureValue invocation)
        {
            effects.Call((InvocationExpression)invocation, owner, into);
        }

        public void Construction(IFailureValue creation)
        {
            effects.Construction((NewExpression)creation, into);
        }

        public void DefaultOf(IMistType defaulted)
        {
            effects.DefaultOf(defaulted, into);
        }

        public void Operator(IMethod applied, IReadOnlyList<IMistType> operands)
        {
            effects.Operator((Method)applied, operands, into);
        }

        public void Enumeration(object loop)
        {
            effects.Enumeration((ForEachStatement)loop, into);
        }
    }
}