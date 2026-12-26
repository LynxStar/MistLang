using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private readonly Method method;

    private readonly BodyRequest facts;

    private int closedTests;

    private readonly Dictionary<object, LoweredLocal> locals = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LoweredLocal, int> lastWrite = [];

    private readonly ReleaseDuties duties;

    private readonly LoweredLocal? self;

    private List<LoweredStatement> current = [];

    private int clock;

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

        if(method is { Modifiers.IsStatic: false, DeclaringType: { } owner })
        {
            self = new LoweredLocal("this", facts.Receiver ?? Holder(owner), LoweredLocalKind.Self, owner);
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
        foreach(var parameter in method.ParametersList)
        {
            lowering.Check(() => lowering.CheckParameter(parameter));
            var type = parameter.Type;
            lowering.Check(() => type = lowering.Close(parameter.Type));
            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter) { Passing = Passing(parameter) };
            lowering.locals[parameter] = local;
            parameters.Add(local);
        }

        foreach(var slot in ValueClosings.Parameters(method, request.Closing))
        {
            var local = new LoweredLocal(slot.Name, ValueClosings.Domain(slot), LoweredLocalKind.Parameter, slot);
            lowering.locals.Add(slot, local);
            parameters.Add(local);
        }

        var block = lowering.Scope(body, () =>
        {
            lowering.Check(lowering.LowerChain);
            lowering.Check(lowering.HoldMember);
            lowering.LowerStatements(body.Statements);
            if(method is MemberBody { Origin: MemberType })
            {
                lowering.EndSteps(method, lowering.SelfHolder(method), routine: true);
            }
        });

        lowering.CheckBody(block);
        var references = new BodyReferences([.. lowering.types], [.. lowering.calls], [.. lowering.fields], lowering.suspends);
        return new LoweredBody(body, parameters, lowering.self, block, references);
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

        if(method.ContextBindingsList.Count > 0)
        {
            Refuse("member: context clause");
        }

        if(method.DeclaringBlock is not null || method.ClosedBlock is not null)
        {
            Refuse("member: extension block member");
        }

        if(method.DeclaringType is null)
        {
            Refuse("member: local function");
        }
        else if(method.DeclaringType is AbstractType && facts.Writer is null)
        {
            Refuse("member: declared on an abstract");
        }
        else if(Enclosing(method.DeclaringType).Exists(Open))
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

        if(method.Modifiers.ReturnsReadonlyRef)
        {
            Refuse("member: returns a reference");
        }
    }

    private void CheckParameter(Parameter parameter)
    {
        if(parameter.Modifier.Direction == ByRefDirection.Out)
        {
            Refuse("parameter: by reference");
        }

        if(parameter.IsFlattened)
        {
            Refuse("parameter: variadic");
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
        if(!ReferenceEquals(closed, type) && OptionalUnionIsUnit(closed) && !OptionalUnionIsUnit(type))
        {
            throw new UnsupportedConstructException("type: a type parameter closed with the unit type, which is a value there and nothing elsewhere");
        }

        return TypeClasses.Unaliased(closed) is MemberType { TypeParametersList.Count: > 0 } definition ? Holder(definition) : closed;
    }

    private IMistType Holder(MemberType declaring)
    {
        return facts.Closing.EnclosingInstantiation(declaring, interner: null) ?? (IMistType)declaring;
    }

    private IMistType TypeOf(Expression expression)
    {
        return expression is ThisExpression && self is not null ? self.Type : Close(expression.Type);
    }

    private static bool OptionalUnionIsUnit(IMistType type)
    {
        return ProgramModel.OptionalUnion.IsVoid(TypeClasses.Unaliased(type));
    }

    private bool Owned(IMistType type)
    {
        return TypeClasses.IsOwned(type, facts.Clones);
    }

    private TypeClass Supported(IMistType type, string role)
    {
        var holds = Owned(type);
        var (found, refusal) = TypeClasses.Of(type, facts.Clones, owned: holds);
        if(refusal is not null)
        {
            Refuse($"{refusal} ({role})");
        }
        else if(found == TypeClass.Unit && role is not ("result" or "parameter"))
        {
            Refuse($"type: unit value ({role})");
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
        clock++;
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

    private void Wrote(Operand target)
    {
        if(target is Place { Root: { } root })
        {
            lastWrite[root] = ++clock;
        }
    }

    private LoweredLocal LocalOf(LocalVariable local)
    {
        var found = Named(local);
        if(inner?.Contains(found) == false)
        {
            _ = shared.Add(found);
        }

        return found;
    }

    private LoweredLocal Named(LocalVariable local)
    {
        if(local.Parameter is { } parameter && locals.TryGetValue(parameter, out var declared))
        {
            return declared;
        }

        if(!locals.TryGetValue(local, out var found))
        {
            if(local.IsReceiver || local.IsContextBound || local.IsClauseBound)
            {
                throw new UnsupportedConstructException("local: receiver or context binding");
            }

            var type = Close(local.Type);
            _ = Supported(type, "local");
            found = new LoweredLocal(local.Name, type, LoweredLocalKind.Declared, local)
            {
                Passing = local.IsRef ? ArgumentPassing.Reference : ArgumentPassing.Value,
            };
            locals[local] = found;
            _ = inner?.Add(found);
        }

        return found;
    }

    private readonly record struct Evaluated(Operand Operand, List<LoweredStatement> Block, int Index, int Clock);

    private Evaluated Mark(Operand operand)
    {
        return new Evaluated(operand, current, current.Count, clock);
    }

    private Operand[] Settle(List<Evaluated> evaluated)
    {
        var settled = new Operand[evaluated.Count];
        for(var i = 0; i < evaluated.Count; i++)
        {
            var at = evaluated[i];
            settled[i] = at.Operand;
            var inserted = 0;
            while(Unsettled(settled[i], at.Clock) is { } read)
            {
                var temporary = Temporary(read.Type, read.Origin);
                at.Block.Insert(at.Index + inserted++, new Declare(read.Origin, temporary, new Copy(read.Origin, read)));
                settled[i] = Rebased(settled[i], read, new LocalValue(read.Origin, temporary));
            }

            if(inserted == 0)
            {
                continue;
            }

            for(var later = i + 1; later < evaluated.Count; later++)
            {
                if(ReferenceEquals(evaluated[later].Block, at.Block) && evaluated[later].Index >= at.Index)
                {
                    evaluated[later] = evaluated[later] with { Index = evaluated[later].Index + inserted };
                }
            }
        }

        return settled;
    }

    private LocalValue? Unsettled(Operand operand, int since)
    {
        return operand switch
        {
            LocalValue { Local.IsTemporary: false } read when lastWrite.GetValueOrDefault(read.Local) > since => read,
            MemberPlace member => Unsettled(member.Holder, since),
            PayloadPlace payload => Unsettled(payload.Optional, since),
            ElementPlace element => Unsettled(element.Holder, since) ?? Unsettled(element.Index, since),
            _ => null,
        };
    }

    private static Operand Rebased(Operand operand, LocalValue read, LocalValue captured)
    {
        return operand switch
        {
            _ when ReferenceEquals(operand, read) => captured,
            MemberPlace member => new MemberPlace(member.Origin, Rebased(member.Holder, read, captured), member.Member, member.Type) { Storage = member.Storage },
            PayloadPlace payload => new PayloadPlace(payload.Origin, (Place)Rebased(payload.Optional, read, captured), payload.Type),
            ElementPlace element => new ElementPlace(element.Origin, Rebased(element.Holder, read, captured), Rebased(element.Index, read, captured), element.Type),
            _ => operand,
        };
    }
}