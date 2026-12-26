using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private sealed record Unit(TypeSubstitution Substitution, IHasTypeParameters Owner, Method? Method = null);

    private static UnionSpecialization Walk(
        ProgramModelClass model, DiagnosticBag diagnostics, Dictionary<MemberType, List<ConstructedType>> types,
        Dictionary<Method, List<IReadOnlyList<IMistType>>> methods, List<MethodUse> calls, BlockMethods blocks,
        DispatchedMethods dispatched, CarriedParameters carried, Dictionary<TypeParameter, MemberType> typeOwners)
    {
        var interner = model.TypeInterner;
        var typeUnits = types.Keys.ToDictionary(type => type, _ => new Dictionary<string, List<Unit>>());
        var methodUnits = new Dictionary<(Method Declaration, string Name), List<Unit>>();
        var sharing = new SharedCopies(interner);
        var units = new Queue<Unit>();
        var conditions = new MemberConditions();
        var growth = new SpecializationGrowth<object>(conditions);
        var limit = new NameLimit(model, diagnostics, types);
        var unions = new InternedMentions<UnionType>(interner.UnionTypes, carried.Of, _ => false);
        var constructions = new InternedMentions<ConstructedType>(interner.ConstructedTypes, carriedBy,
            constructed => constructed.Enclosing is null && constructed.Definition is MemberType { DeclaringType: not null } nested && types.ContainsKey(nested));

        IEnumerable<TypeParameter> carriedBy(ConstructedType constructed)
        {
            return constructed.Definition is MemberType definition && types.ContainsKey(definition)
                ? carried.Of(constructed).Concat(carried.OfCopy(constructed))
                : carried.Of(constructed);
        }

        IEnumerable<TypeParameter> openIn(Method method, IReadOnlyList<IMistType> arguments)
        {
            return TypeParameterReach.Copied(method.DeclaringType, arguments).Concat(arguments.SelectMany(TypeParameterReach.Spelled)
                .Where(parameter => typeOwners.TryGetValue(TypeParameterReach.Source(parameter), out var owner) && types.ContainsKey(owner)));
        }

        var mentions = new EmittedMentions(model, declaration => declaration switch
        {
            MemberType type when types.TryGetValue(type, out var closings) => closings.Count,
            Method method when methods.TryGetValue(method, out var copies) => copies.Count,
            _ => null,
        }, node => BlockMethods.UseIn(node) is { } use ? use.NameOver(blocks.Arguments(use)) : null);
        var unwritten = new List<(ConstructedType Construction, Unit Unit)>();

        bool isWritten(ConstructedType constructed)
        {
            return carried.OfCopy(constructed).Any(parameter => typeOwners.TryGetValue(TypeParameterReach.Source(parameter), out var owner) && mentions.Writes(owner, constructed));
        }

        bool isCopy(ConstructedType closing)
        {
            return closing.Definition is MemberType definition && types.ContainsKey(definition)
                && IsClosedInstance(closing, carried.Of)
                && carried.OfCopy(closing).Count == 0
                && !HoldsUnspelled(closing);
        }

        void combine(List<Unit> receiver, Method method, TypeSubstitution own, List<Unit> copies)
        {
            var type = receiver[0];
            var combined = new Unit(type.Substitution.Extend(own), type.Owner, method);
            receiver.Add(combined);
            copies.Add(combined);
            units.Enqueue(combined);
        }

        IReadOnlyList<Unit>? admitType(ConstructedType closing, NameCheck check = NameCheck.Admission)
        {
            if(!isCopy(closing) || closing.Definition is not MemberType definition
                || limit.Refuses(closing, TypeSubstitution.Empty, isSettled: true, _ => true, check))
            {
                return null;
            }

            var receivers = typeUnits[definition];
            var key = InstanceKey(closing);
            if(receivers.TryGetValue(key, out var known))
            {
                return known;
            }

            var list = types[definition];
            var candidate = Normalized(closing, interner);
            list.Add(candidate);
            if(limit.RefusesDeferred())
            {
                return null;
            }

            var substitution = TypeSubstitution.ForReceiver(candidate);
            var unit = new Unit(substitution, definition);
            var receiver = new List<Unit> { unit };
            receivers.Add(key, receiver);
            units.Enqueue(unit);

            foreach(var method in definition.MethodsList)
            {
                foreach(var arguments in methods.GetValueOrDefault(method) ?? [])
                {
                    var methodKey = (method, Name(method.Name, arguments));
                    combine(receiver, method, TypeSubstitution.ForMethod(method, arguments), methodUnits[methodKey]);
                }
            }

            foreach(var unnamed in sharing.Admitted(candidate, list))
            {
                _ = admitType(unnamed);
            }

            return receiver;
        }

        IReadOnlyList<Unit> admitMethod(Method method, IReadOnlyList<IMistType> closing, NameCheck check = NameCheck.Admission)
        {
            var parameters = blocks.ParametersOf(method);
            if(!methods.TryGetValue(method, out var list) || openIn(method, closing).Any()
                || limit.Refuses(method, parameters, closing, TypeSubstitution.Empty, isSettled: true, _ => true, check))
            {
                return [];
            }

            var arguments = Normalized(parameters, closing);
            var key = (method, Name(method.Name, arguments));
            if(methodUnits.TryGetValue(key, out var known))
            {
                return known;
            }

            list.Add(arguments);

            var own = TypeSubstitution.ForParameters(parameters, arguments);
            var copies = new List<Unit>();
            if(method.DeclaringType is MemberType declaring && typeUnits.TryGetValue(declaring, out var receivers))
            {
                foreach(var receiver in receivers.Values)
                {
                    combine(receiver, method, own, copies);
                }
            }
            else
            {
                var unit = new Unit(own, method);
                units.Enqueue(unit);
                copies.Add(unit);
            }

            methodUnits.Add(key, copies);
            return copies;
        }

        // A closing found later can emit the member that writes a construction no emitted member wrote before it.
        bool resumes()
        {
            foreach(var entry in unwritten.Where(entry => isWritten(entry.Construction)).ToList())
            {
                _ = unwritten.Remove(entry);
                units.Enqueue(entry.Unit);
            }

            return units.Count > 0;
        }

        foreach(var constructed in interner.ConstructedTypes.ToList())
        {
            _ = admitType(constructed);
        }

        foreach(var call in calls.Where(call => call.Admits(call.Arguments)))
        {
            _ = admitMethod(call.Method, call.Arguments);
        }

        var reaching = calls.Where(call => methods.ContainsKey(call.Method))
            .Select(call => (Call: call, Parameters: openIn(call.Method, call.Arguments).Select(TypeParameterReach.Source).ToHashSet()))
            .Where(entry => entry.Parameters.Count > 0)
            .ToList();

        while(!limit.IsPassed && (units.Count > 0 || resumes()))
        {
            _ = visit(units.Dequeue(), null);
        }

        void replay(IReadOnlyList<Unit> starts, IReadOnlyList<IReadOnlyList<object>> loop)
        {
            var visited = new HashSet<(Unit, int)>();
            var pending = new Stack<(Unit Unit, int Step)>();
            push(starts, 0);
            while(!limit.IsPassed && pending.TryPop(out var current))
            {
                if(!visited.Add(current))
                {
                    continue;
                }

                foreach(var use in loop[current.Step])
                {
                    if(visit(current.Unit, use) is { } next)
                    {
                        push(next, (current.Step + 1) % loop.Count);
                    }

                    if(limit.IsPassed)
                    {
                        return;
                    }
                }
            }

            void push(IReadOnlyList<Unit> copies, int step)
            {
                for(var i = copies.Count - 1; i >= 0; i--)
                {
                    pending.Push((copies[i], step));
                }
            }
        }

        IReadOnlyList<Unit>? visit(Unit unit, object? only)
        {
            var (substitution, owner, methodOwner) = unit;
            var preview = only is null ? NameCheck.Preview : NameCheck.Replay;
            var admission = only is null ? NameCheck.Admission : NameCheck.Replay;
            HashSet<TypeParameter> sources = [.. blocks.ParametersOf(owner), .. methodOwner?.TypeParametersList ?? []];
            var states = only is null ? growth.States(owner, blocks.ParametersOf(owner), methodOwner, substitution) : null;

            void check(IReadOnlyList<Unit> next, object written, IHasTypeParameters declaration, IReadOnlyList<IMistType> arguments)
            {
                if(states is null || next.Count == 0)
                {
                    return;
                }

                // The first unit binds the target parameters. Replay also needs every pairing of receiver and method arguments.
                foreach(var loop in growth.Loops(written, declaration, arguments, next[0].Substitution, substitution, states, blocks.ParametersOf(declaration)))
                {
                    replay(next, loop);
                    if(limit.IsPassed)
                    {
                        return;
                    }
                }
            }

            var writer = owner as MemberType;
            var excluded = conditions.Excluded(writer, substitution);
            bool isExcluded(object name)
            {
                return excluded.Count > 0 && mentions.IsWrittenOnlyBy(writer!, name, excluded);
            }

            bool isOpenHere(TypeParameter parameter)
            {
                return sources.Contains(TypeParameterReach.Source(parameter));
            }

            bool isSettled(IEnumerable<TypeParameter> parameters)
            {
                return parameters.All(parameter => substitution.Bindings.ContainsKey(TypeParameterReach.Source(parameter)))
                    && !substitution.Bindings.Values.Any(TypeParameterOccurrences.BearsUnknown);
            }

            var candidates = only switch
            {
                null => constructions.Of(sources),
                ConstructedType type => [type],
                _ => [],
            };
            var closing = candidates.Where(constructed => !blocks.IsOnlyInAnother(owner, constructed) && conditions.Admit(constructed, substitution)
                && !isExcluded(constructed.FullyQualifiedName)).ToList();
            if(closing.Exists(constructed => constructed.Definition is MemberType definition && types.ContainsKey(definition)
                && (carried.Of(constructed).Any(isOpenHere) || (carriedBy(constructed).Any(isOpenHere) && isWritten(constructed)))
                && limit.Refuses(constructed, substitution, isSettled(carriedBy(constructed)), isCopy, preview)))
            {
                return null;
            }

            if(only is null)
            {
                foreach(var union in unions.Of(sources).Where(union => conditions.Admit(union, substitution) && !isExcluded(union.FullyQualifiedName)))
                {
                    _ = substitution.Apply(union, interner);
                }
            }

            foreach(var constructed in closing)
            {
                var isOpen = carried.Of(constructed).Any(isOpenHere);
                if(!isOpen && carriedBy(constructed).Any(isOpenHere))
                {
                    isOpen = isWritten(constructed);
                    if(!isOpen)
                    {
                        unwritten.Add((constructed, unit));
                    }
                }

                var gainsEnclosing = constructed.Enclosing is null
                    && constructed.Definition is MemberType { DeclaringType: { } declaring } nested
                    && types.ContainsKey(nested)
                    && substitution.EnclosingInstantiation(declaring, interner: null) is not null;
                if((isOpen || gainsEnclosing) && substitution.Apply(constructed, interner) is ConstructedType closed)
                {
                    var next = admitType(closed, admission);
                    if(only is not null || limit.IsPassed)
                    {
                        return next;
                    }

                    if(isOpen && next is not null)
                    {
                        check(next, constructed, next[0].Owner, constructed.TypeArguments);
                        if(limit.IsPassed)
                        {
                            return null;
                        }
                    }
                }
            }

            foreach(var (call, parameters) in reaching)
            {
                var (method, arguments, _) = call;
                if((only is null || ReferenceEquals(call, only)) && parameters.Overlaps(sources)
                    && !blocks.IsOnlyInAnother(owner, call) && arguments.All(argument => conditions.Admit(argument, substitution))
                    && !isExcluded(call.NameOver(arguments)))
                {
                    if(limit.Refuses(method, blocks.ParametersOf(method), arguments, substitution, call.Slot is null && isSettled(openIn(method, arguments)),
                        copied => call.Admits(copied) && !openIn(method, copied).Any(), preview))
                    {
                        break;
                    }

                    var closed = arguments.Select(argument => substitution.Apply(argument, interner)).ToList();
                    if(call.Admits(closed))
                    {
                        var next = admitMethod(method, closed, admission);
                        if(only is not null || limit.IsPassed)
                        {
                            return next;
                        }

                        check(next, call, method, arguments);
                        if(limit.IsPassed)
                        {
                            return null;
                        }
                    }
                }
            }

            return null;
        }

        foreach(var (definition, closings) in types)
        {
            _ = closings.RemoveAll(closing => sharing.Copies.ContainsKey((definition, SpelledName(closing))));
        }

        return new UnionSpecialization(types, methods, blocks, dispatched, interner, sharing.Copies, limit.IsPassed);
    }
}