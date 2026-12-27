using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private readonly Method method;

    private readonly BodyRequest facts;

    private int closedTests;

    private readonly Dictionary<object, LoweredLocal> locals = new(ReferenceEqualityComparer.Instance);

    private readonly ReleaseDuties duties;

    private LoweredLocal? self;

    private List<LoweredStatement> current = [];

    private int temporaries;

    private BodyLowering(BodyRequest facts, BodyRefusals? refusals)
    {
        method = facts.Method;
        duties = facts.Duties;
        this.facts = facts;
        this.refusals = refusals;
        visited = refusals is null ? null : new(ReferenceEqualityComparer.Instance);
        delivered = Close(method.ReturnType);
        if(method.Modifiers.IsAsync)
        {
            delivered = TypeClasses.Awaited(delivered) ?? delivered;
        }

        if(method is { Modifiers.IsStatic: false, DeclaringType: { } owner, DeclaringBlock: null })
        {
            var receiver = facts.Receiver ?? Holder(owner);
            self = new LoweredLocal("this", receiver, LoweredLocalKind.Self, owner)
            {
                Passing = ProgramFacts.ReceiverPassing(receiver),
            };
        }
    }

    public static LoweredBody Lower(BodyRequest request)
    {
        return Lower(request, null);
    }

    private static LoweredBody Lower(BodyRequest request, BodyRefusals? refusals)
    {
        var lowering = new BodyLowering(request, refusals);
        var method = request.Method;
        var body = request.Body;
        lowering.Check(lowering.CheckMember);
        var parameters = new List<LoweredLocal>();
        if(ProgramFacts.ExtensionReceiver(method) is { } receiver)
        {
            var type = lowering.Close(receiver.Type);
            if(lowering.Owned(type))
            {
                lowering.Refuse("extension on an owned receiver");
            }

            var local = new LoweredLocal(receiver.Name, type, LoweredLocalKind.Parameter, receiver);
            lowering.locals.Add(receiver, local);
            parameters.Add(local);
        }

        foreach(var parameter in method.ParametersList)
        {
            lowering.Check(() => lowering.CheckParameter(parameter));
            var type = parameter.Type;
            lowering.Check(() => type = lowering.Close(parameter.Type));
            var passing = ProgramFacts.Written(parameter);
            lowering.Check(() => passing = lowering.Passing(parameter, type));
            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter) { Passing = passing };
            lowering.locals[parameter] = local;
            parameters.Add(local);
        }

        var receiverLocal = lowering.self;
        if(ProgramFacts.ImplicitReceiver(method) is { } implicitReceiver)
        {
            lowering.self = lowering.locals[implicitReceiver];
        }

        if(method is MemberBody { Origin: PropertyAccessor { ValueParameter: { } value } })
        {
            lowering.locals[value] = parameters[^1];
        }

        foreach(var slot in ProgramFacts.ValueParameters(method, request.Closing))
        {
            var local = new LoweredLocal(slot.Name, ProgramFacts.Domain(slot), LoweredLocalKind.ValueParameter, slot);
            lowering.locals.Add(slot, local);
            parameters.Add(local);
        }

        var block = lowering.Scope(body, () =>
        {
            lowering.Check(lowering.HoldParameters);
            void statements()
            {
                if(method is Constructor initializing)
                {
                    lowering.Check(() => lowering.InstallFields(initializing));
                }

                lowering.Check(lowering.HoldStorage);
                lowering.Check(lowering.BindContexts);
                lowering.LowerStatements(body.Statements);
            }

            if(method is CastOperator { CopiesClone: true } conversion)
            {
                lowering.CopyStorage(conversion, parameters[0]);
            }
            else if(method is Constructor constructor)
            {
                request.Content.Of(constructor).Enter(
                    (chain, sibling) => lowering.Check(() => lowering.LowerChain(chain, sibling)), statements);
            }
            else
            {
                statements();
            }

            if(lowering.current is not [.., Return or Unreachable])
            {
                lowering.Deliver(body);
            }

            if(method is MemberBody { Origin: MemberType })
            {
                lowering.EndSteps(method, lowering.SelfHolder(method), routine: true);
            }
        });

        lowering.CheckBody(block);
        var references = new BodyReferences([.. lowering.types], [.. lowering.calls], [.. lowering.fields]);
        return new LoweredBody(body, parameters, receiverLocal, block, references);
    }

    private void CheckMember()
    {
        if(method is Constructor { Modifiers.IsStatic: true })
        {
            Refuse("member: static constructor");
        }

        if(method.SourceDeclaration is not null || method.TypeParametersList.Exists(Open))
        {
            Refuse("member: open generic method");
        }

        if(method.DeclaringBlock is { } block)
        {
            if(block.TypeParametersList.Exists(Open))
            {
                Refuse("member: extension block member");
            }
        }
        else if(method is { DeclaringType: null } and not MemberBody { Origin: EnumMember })
        {
            Refuse("member: local function");
        }
        else if(method.DeclaringType is AbstractType && facts.Writer is null)
        {
            Refuse("member: declared on an abstract");
        }
        else if(method.DeclaringType is { } declaring && Enclosing(declaring).Exists(Open))
        {
            Refuse("member: declared in an open generic type");
        }
        else if(self is not null)
        {
            _ = Supported(self.Type, "receiver");
        }

        if(method is not Constructor && !OptionalUnionIsUnit(Close(method.ReturnType)))
        {
            _ = Supported(Close(method.ReturnType), "result");
        }
    }

    private void CheckParameter(Parameter parameter)
    {
        if(parameter.Modifier.Direction == ByRefDirection.Out)
        {
            Refuse("parameter: output reference");
        }

        _ = Supported(Close(parameter.Type), "parameter");
    }

    private static List<TypeParameter> Enclosing(MemberType type)
    {
        var parameters = new List<TypeParameter>();
        for(IMistType? outer = type; outer is not null; outer = outer.DeclaringType)
        {
            if(outer is MemberType generic)
            {
                parameters.AddRange(generic.TypeParametersList);
            }
        }

        return parameters;
    }

    private bool Open(TypeParameter parameter)
    {
        return TypeParameterOccurrences.In(Close(parameter)).Count > 0;
    }

    private IMistType Close(IMistType type)
    {
        var closed = facts.Values.Canonical(facts.Closing.Apply(type, interner: null));
        return TypeClasses.Unaliased(closed) is MemberType { TypeParametersList.Count: > 0 } definition ? Holder(definition) : closed;
    }

    private IMistType Holder(MemberType declaring)
    {
        return facts.Closing.EnclosingInstantiation(declaring, interner: null) ?? (IMistType)declaring;
    }

    private IMistType TypeOf(Expression expression)
    {
        if(expression is MemberAccessExpression access && (facts.Content.PackLength(access) is not null || IsSequenceLength(access)))
        {
            return facts.Integer;
        }

        return expression is ThisExpression && self is not null ? self.Type : Close(expression.Type);
    }

    private bool IsSequenceLength(MemberAccessExpression access)
    {
        return access is { MemberName: "Length", IsConditional: false } && TypeClasses.SequenceElement(TypeOf(access.Receiver)) is not null;
    }

    private static bool OptionalUnionIsUnit(IMistType type)
    {
        return ProgramModel.OptionalUnion.IsVoid(TypeClasses.Unaliased(type));
    }

    private bool Owned(IMistType type)
    {
        return ProgramFacts.IsOwned(type, facts.Clones);
    }

    private TypeClass Supported(IMistType type, string role)
    {
        var holds = Owned(type);
        var (found, refusal) = TypeClasses.Of(type, facts.Clones, owned: holds);
        if(refusal is not null)
        {
            Refuse($"{refusal} ({role})");
        }

        return found;
    }

    private TypeClass ClassOf(IMistType type)
    {
        return TypeClasses.Of(type, facts.Clones, owned: true).Class;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || TypeIdentity.Same(left, right);
    }

    private void Emit(LoweredStatement statement)
    {
        current.Add(statement);
    }

    private LoweredBlock Scope(object? origin, Action fill)
    {
        var block = new LoweredBlock(origin);
        var enclosing = current;
        current = block.Statements;
        try
        {
            fill();
        }
        finally
        {
            current = enclosing;
        }

        return block;
    }

    private LoweredLocal Temporary(IMistType type, object? origin)
    {
        return new LoweredLocal($"t{++temporaries}", type, LoweredLocalKind.Temporary, origin);
    }

    private Operand Hold(Operation operation)
    {
        if(operation is Copy copy)
        {
            return copy.Value;
        }

        if(OptionalUnionIsUnit(operation.Type))
        {
            Emit(new Evaluate(operation.Origin, operation));
            return new Constant(operation.Origin, null, operation.Type, ConstantKind.Unit);
        }

        var temporary = Temporary(operation.Type, operation.Origin);
        Emit(new Declare(operation.Origin, temporary, operation));
        return new LocalValue(operation.Origin, temporary);
    }

    private LoweredLocal LocalOf(LocalVariable local)
    {
        if(local.Parameter is { } parameter && locals.TryGetValue(parameter, out var declared))
        {
            return declared;
        }

        if(!locals.TryGetValue(local, out var found))
        {
            if(local.IsClauseBound && contexts.TryGetValue(local.Name, out var context))
            {
                return context;
            }

            if(local.IsReceiver || local.IsContextBound)
            {
                throw new UnsupportedConstructException("local: receiver or context binding");
            }

            var type = Close(local.Type);
            _ = Supported(type, "local");
            found = new LoweredLocal(local.Name, type, LoweredLocalKind.Declared, local)
            {
                Passing = local switch
                {
                    { IsRef: false } => ArgumentPassing.Value,
                    { IsReadonly: true } => ArgumentPassing.ReadonlyReference,
                    _ => ArgumentPassing.Reference,
                },
                Scoped = local.IsRef && facts.Content.Scoped(facts.Body, local),
            };
            locals[local] = found;
        }

        return found;
    }

    private Operand Snapshot(Operand value)
    {
        return facts.Content.Settle(value, read => Capture(new Copy(read.Origin, read)));
    }
}