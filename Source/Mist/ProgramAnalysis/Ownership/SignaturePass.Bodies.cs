using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What the pass starts from: the one function that says what the body check is handed for a member, the facts a
/// declaration writes, and which signatures are summed into which. A parameter is a local only where the body names
/// it, so <see cref="BodyOf"/> makes the local of one it does not name: an <c>owned</c> parameter then still ends
/// where its member exits, and what its drop reads from context is the member's read (ownership-v3 Requirement
/// 20.2). A member of an Ordinary_Type has no level, and neither has one .NET declares (Requirements 11 and 21.6).
/// </summary>
internal sealed partial class SignaturePass
{
    internal static CheckedBody BodyOf(object member, PropertyAccessor? accessor, MemberSignature tried)
    {
        return Tried(Shape(member, accessor), accessor, tried);
    }

    private static CheckedBody BodyOf(Checked body, MemberSignature tried)
    {
        return Tried(body.Shape, body.Accessor, tried);
    }

    private static CheckedBody Tried(CheckedBody shape, PropertyAccessor? accessor, MemberSignature tried)
    {
        var self = shape.Member switch
        {
            Constructor or Field => Holder.Borrowed,
            Property when accessor is null => Holder.Borrowed,
            Method { DeclaringType: ConcreteType } drop when OwnedTypes.IsDrop(drop) => Holder.Dropping,
            _ => BodyCheck.Held(tried.Level),
        };

        return shape with { This = self, Reads = tried.Reads };
    }

    private static CheckedBody Shape(object member, PropertyAccessor? accessor)
    {
        var run = (object?)accessor?.Body ?? accessor?.ExpressionBody;

        return (member, run) switch
        {
            (Constructor constructor, _) => Rooted(member, [.. constructor.ChainArgumentsList, constructor.Body!], constructor.Body!, constructor.ParametersList),
            (Method method, _) => Rooted(member, [method.Body!], method.Body!, method.ParametersList),
            (Property property, { } ran) => Rooted(member, [ran], ran, []) with { Returns = Result(property.Getter, accessor, property.Type, property.Modifiers.IsRef) },
            (Indexer indexer, { } ran) => Rooted(member, [ran], ran, indexer.ParametersList) with { Returns = Result(indexer.Getter, accessor, indexer.Type, indexer.Modifiers.IsRef) },
            (LambdaExpression lambda, _) => new CheckedBody(lambda, [(object?)lambda.Body ?? lambda.Result!], Holder.ReadonlyRef)
            {
                Body = (object?)lambda.Body ?? lambda.Result,
                Parameters = [.. lambda.Parameters],
                Returns = lambda.Result is null || (Yielded(lambda) is { } yielded && OptionalUnion.IsVoid(yielded)) ? null : new BodyResult(Yielded(lambda), IsRef: false),
                Nesting = Nesting.Function,
            },
            (LocalFunctionStatement function, _) => new CheckedBody(function.Function, [function.Body], Holder.ReadonlyRef)
            {
                Body = function.Body,
                Parameters = [.. function.Parameters],
                Nesting = Nesting.Function,
            },
            (AsyncBlockExpression block, _) => new CheckedBody(block, [block.Body], Holder.ReadonlyRef) { Body = block.Body, Nesting = Nesting.Task },
            (Field { Initializer: { } stored }, _) => new CheckedBody(member, [stored], Holder.Borrowed) { Initializes = member },
            (Property { Initializer: { } stored }, null) => new CheckedBody(member, [stored], Holder.Borrowed) { Initializes = member },
            _ => new CheckedBody(member, [member], Holder.ReadonlyRef),
        };
    }

    private static CheckedBody Rooted(object member, ImmutableArray<object> roots, object body, IReadOnlyList<Parameter> declared)
    {
        var named = declared.Count == 0
            ? []
            : roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>().Select(reference => reference.Local).Where(local => local.Parameter is not null).Distinct().ToList();

        return new CheckedBody(member, roots, Holder.ReadonlyRef)
        {
            Body = body,
            Parameters = [.. declared.Select(parameter => named.Find(local => ReferenceEquals(local.Parameter, parameter)) ?? BodyBinder.ParameterLocal(parameter))],
        };
    }

    private static BodyResult? Result(PropertyAccessor? getter, PropertyAccessor? run, IMistType type, bool isRef)
    {
        return run is { ExpressionBody: not null } && ReferenceEquals(run, getter) ? new BodyResult(type, isRef) : null;
    }

    private static IMistType? Yielded(LambdaExpression lambda)
    {
        return lambda.Type is FunctionType { ReturnType: var returned } ? lambda.IsAsync ? TaskResult.Of(returned) ?? returned : returned : null;
    }

    private void Enter(SourceRoot root)
    {
        switch(root.Member)
        {
            case Method method when ReferenceEquals(method.Body, root.Root):
                Add(Slot.Member, method, method, null, Leveled(method.Modifiers, (IMistType?)method.DeclaringType ?? method.DeclaringBlock?.ResolvedReceiverType), default);
                break;

            case Method:
                break;

            case Property property when PurityInference.AccessorOf(property.Getter, property.Setter, root.Root) is { } accessor:
                Add(SlotOf(accessor, property.Getter), property, property, accessor, Leveled(property.Modifiers, (IMistType?)property.DeclaringType ?? property.DeclaringBlock?.ResolvedReceiverType), Stated(property.Modifiers, accessor));
                break;

            case Indexer indexer when PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root.Root) is { } accessor:
                Add(SlotOf(accessor, indexer.Getter), indexer, indexer, accessor, Leveled(indexer.Modifiers, indexer.DeclaringType), Stated(indexer.Modifiers, accessor));
                break;

            case Property or Field:
                Add(Slot.Initializer, root.Root, root.Member, null, leveled: false, default);
                break;

            default:
                Add(Slot.Initializer, root.Root, root.Root, null, leveled: false, default);
                break;
        }
    }

    private void Add(Slot slot, object key, object member, PropertyAccessor? accessor, bool leveled, Promise written, bool nested = false)
    {
        var table = Table(slot);

        if(table.ContainsKey(key))
        {
            return;
        }

        var declared = member switch
        {
            Method method => method,
            LocalFunctionStatement function => function.Function,
            _ => null,
        };
        var inferred = slot == Slot.Initializer || member is AsyncBlockExpression ? Promise.None : promises((object?)accessor ?? declared ?? member);
        var body = new Checked(slot, key, member, accessor, Shape(member, accessor), leveled, written, inferred);

        bodies.Add(body);
        table[key] = new MemberSignature(LevelOf(body, ThisTier.None), declared is null ? [] : Clauses(declared), ReturnsFresh: slot != Slot.Initializer, []) { Readonly = inferred.Readonly || written.Readonly };

        foreach(var node in nested ? [] : body.Shape.Roots.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            switch(node)
            {
                case LambdaExpression or AsyncBlockExpression:
                    Add(Slot.Member, node, node, null, leveled: false, default, nested: true);
                    break;

                case LocalFunctionStatement function:
                    Add(Slot.Member, function.Function, function, null, leveled: false, default, nested: true);
                    break;
            }
        }
    }

    private void Declare(MemberType type)
    {
        foreach(var method in type.EnumerateDelegates().Where(method => method.Body is null))
        {
            var level = method is Constructor ? ThisTier.None : Bodiless(method.Modifiers, type, method.DeclaredThisTier, Promise.Declared(method.Modifiers));

            members[method] = new MemberSignature(level, Clauses(method), CloneCalls.IsSlot(method), []) { Readonly = promises(method).Readonly };
        }

        foreach(var property in type.PropertiesList)
        {
            Declare(property, property.Modifiers, property.Getter, property.Setter, type);
        }

        foreach(var indexer in type.IndexersList)
        {
            Declare(indexer, indexer.Modifiers, indexer.Getter, indexer.Setter, type);
        }

        if(type is not ConcreteType { DerivedClone: { } clone } concrete)
        {
            return;
        }

        members[clone] = new MemberSignature(Leveled(clone.Modifiers, type) ? ThisTier.ReadonlyRef : ThisTier.None, [], ReturnsFresh: true, []);

        for(var holder = concrete; holder is not null; holder = holder.BaseType is { } inherited ? PurityJudge.DefinitionOf(inherited) as ConcreteType : null)
        {
            foreach(var field in holder.FieldsList.Where(field => !field.Modifiers.IsStatic && clones.Judge(field.Type).IsClonable))
            {
                if(PurityJudge.CloneOf(field.Type) is { } called)
                {
                    sums.Add(new Sum(members, clone, members, called.SourceDeclaration ?? called));
                }
            }
        }
    }

    private void Declare(object declared, MemberModifiers modifiers, PropertyAccessor? getter, PropertyAccessor? setter, MemberType type)
    {
        foreach(var accessor in new[] { getter, setter }.OfType<PropertyAccessor>())
        {
            var isSetter = ReferenceEquals(accessor, setter);
            accessors[accessor] = (declared, isSetter);

            if(accessor.Body is not null || accessor.ExpressionBody is not null)
            {
                continue;
            }

            var stated = Stated(modifiers, accessor);
            var level = Bodiless(modifiers, type, null, stated);
            var held = level == ThisTier.None ? level
                : isSetter ? Levels.OfSetter()
                : accessor.IsAuto && type is not AbstractType ? Levels.OfGetter(auto: true, stated, Promise.None, ThisTier.None)
                : level;

            (isSetter ? setters : getters)[declared] = new MemberSignature(held, [], false, []) { Readonly = stated.Readonly || promises(accessor).Readonly };
        }
    }

    private void Total(ConcreteType type, TypeInterner interner)
    {
        foreach(var (_, slot, answer, _) in ContextCalls.Answers(type, interner))
        {
            sums.Add(new Sum(members, slot, members, answer.Member.SourceDeclaration ?? answer.Member));
        }

        foreach(var (_, slot, answering) in ContextCalls.AccessorAnswers(type, interner))
        {
            if(accessors.TryGetValue(slot, out var asked) && accessors.TryGetValue(answering, out var filler))
            {
                sums.Add(new Sum(asked.IsSetter ? setters : getters, asked.Declared, filler.IsSetter ? setters : getters, filler.Declared));
            }
        }

        var constructors = type.ConstructorsList.FindAll(constructor => !constructor.Modifiers.IsStatic);

        foreach(var constructor in constructors)
        {
            Runs(constructor, PurityInference.InstanceInitializers(constructor), constructor.ChainedConstructor is null ? PurityJudge.ChainedOf(constructor) : null);
        }

        if(constructors.Count == 0 && !type.IsIntrinsic)
        {
            Runs(type, PurityInference.InstanceInitializers(type), PurityJudge.ChainedOf(type));
        }
    }

    private void Runs(object constructor, IEnumerable<Expression> stored, object? chained)
    {
        sums.AddRange(stored.Select(initializer => new Sum(members, constructor, initializers, initializer)));

        if(chained is not null)
        {
            sums.Add(new Sum(members, constructor, members, chained));
        }
    }

    private ThisTier Bodiless(MemberModifiers modifiers, MemberType type, ThisTier? written, Promise stated)
    {
        var foreign = modifiers.IsClrProjected || type.Modifiers.IsClrProjected;

        return foreign || modifiers.IsStatic || !(type is AbstractType || OwnedTypes.IsOwnedType(type, clones)) ? ThisTier.None : Levels.OfAbstractMember(written, stated);
    }

    private bool Leveled(MemberModifiers modifiers, IMistType? receiver)
    {
        return !modifiers.IsStatic && receiver is not null && OwnedTypes.IsOwnedType(receiver, clones);
    }

    private ImmutableArray<ContextRead> Clauses(Method method)
    {
        return [.. method.ContextBindingsList.Where(binding => OwnedTypes.IsOwnedValue(binding.ContextType, clones)).Select(binding => new ContextRead(binding.ContextType, Holder.Frozen))];
    }

    private static Promise Stated(MemberModifiers modifiers, PropertyAccessor accessor)
    {
        return Promise.Declared(modifiers).Join(accessor.OwnModifiers is { } own ? Promise.Declared(own) : Promise.None);
    }

    private static Slot SlotOf(PropertyAccessor accessor, PropertyAccessor? getter)
    {
        return ReferenceEquals(accessor, getter) ? Slot.Getter : Slot.Setter;
    }
}