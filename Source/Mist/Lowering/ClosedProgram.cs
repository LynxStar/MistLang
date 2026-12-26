using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed record ClosedMember(ClosedSignature Signature, LoweredBody Body);

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer, TypeParameter? Slot = null);

internal sealed record SignatureOnly(ClosedSignature Signature, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, MemberType Declaration, MemberTable Table,
    ImmutableArray<ClosedMember> Members, ImmutableArray<SignatureOnly> Signatures)
{
    public ImmutableHashSet<Method> Overrides { get; init; } = [];

    public ImmutableArray<ClosedField> Fields => Table.Fields;
}

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);

internal sealed class CloseDeclarations(
    Func<ClosedSignature, LoweredBody> lower,
    StagedCensus? census = null,
    Action<ClosedSignature, BodyRefusals>? inspect = null, Func<ConcreteType, IEnumerable<Method>>? overrides = null,
    ValueClosings? closings = null)
{
    private readonly ValueClosings values = closings ?? new();
    private readonly HashSet<IMistType> types = new(Defaultability.ClosingComparer);
    private readonly Dictionary<IMistType, ClosedType> declarations = new(Defaultability.ClosingComparer);
    private readonly List<SignatureOnly> signatures = [];
    private readonly HashSet<MethodKey> methods = [];
    private readonly Queue<ClosedSignature> pending = new();
    private readonly List<ClosedSignature> supplied = [];
    private readonly List<ClosedMember> members = [];

    public static ClosedProgram Build(MistAssembly project, AnalysisHandoff analysis,
        StagedCensus? census = null, IEnumerable<MistAssembly>? assemblies = null)
    {
        var entry = EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class),
            EntryPointSelection.None => null,
            _ when census is not null => CensusRoots.RefusedEntry(project, census),
            _ => throw new UnsupportedConstructException("top-level statements or an unresolved entry point"),
        };
        var units = census is null ? project.CompilationUnits : CensusRoots.Units(project, assemblies ?? [project], census);
        if(census is null && units.Any(unit => unit.Extensions.Count > 0))
        {
            throw new UnsupportedConstructException("extension blocks");
        }

        var closings = new ValueClosings();
        var closure = new CloseDeclarations(signature => BodyCheck.Lower(bodyRequest(signature)), census,
            (signature, refusals) => refusals.Attempt(() => BodyLowering.Inspect(bodyRequest(signature), refusals)), analysis.Overrides, closings);
        return closure.From(entry, units.SelectMany(unit => unit.Types));

        BodyRequest bodyRequest(ClosedSignature signature)
        {
            return analysis.Request(signature.Key.Declaration, signature.Closing) with
            {
                Receiver = signature.Key.Owner,
                Writer = signature.Writer,
                Values = closings,
            };
        }
    }

    public ClosedProgram From(Method? entry, IEnumerable<DeclaredType> roots)
    {
        var start = entry is null ? null : MethodKey.Plain(entry);
        if(start is not null)
        {
            Reach(start);
        }

        foreach(var root in roots)
        {
            if(root is TypeAlias { AliasedType: not null })
            {
                continue;
            }

            if(root is not MemberType type)
            {
                var reason = $"declaration {root.GetType().Name} {root.Name}";
                if(census is null)
                {
                    throw new UnsupportedConstructException(reason);
                }

                Reach(root);
                census.Refuse(root.FullyQualifiedName, "", StagedCensus.Origin(root), reason);
                continue;
            }

            if(type.TypeParametersList.Count != 0)
            {
                continue;
            }

            Reach(type);
            if(declarations.TryGetValue(type, out var declared))
            {
                ReachMembers(declared.Table);
            }
        }

        while(pending.TryDequeue(out var signature))
        {
            var body = census is null ? lower(signature) : census.Lower(signature, lower, inspect);
            if(body is null)
            {
                continue;
            }

            members.Add(new ClosedMember(signature, body));
            foreach(var type in body.References.Types)
            {
                Reach(type);
            }

            foreach(var called in body.References.Calls)
            {
                Reach(called);
            }
        }

        var byOwner = members.ToLookup(member => member.Signature.Key.Owner, Defaultability.ClosingComparer);
        var byType = signatures.ToLookup(item => item.Signature.Key.Owner, Defaultability.ClosingComparer);
        var closed = declarations.Values.Select(type => type with
        {
            Members = [.. byOwner[type.Type]],
            Signatures = [.. byType[type.Type]],
        });
        return new ClosedProgram(start, [.. closed], [.. types], [.. supplied]);
    }

    private void Reach(MethodKey key)
    {
        if(!methods.Add(key))
        {
            return;
        }

        if(census is null)
        {
            ReachMember(key);
        }
        else
        {
            census.Reach(key);
            census.Attempt(key.Owner.FullyQualifiedName, StagedCensus.MemberName(key), StagedCensus.Origin(key.Owner), () => ReachMember(key));
        }
    }

    private void ReachMember(MethodKey key)
    {
        var method = key.Declaration;
        if(method.TypeParametersList.Count != key.Arguments.Length)
        {
            throw new UnsupportedConstructException($"open method {method.Name}");
        }

        Reach(key.Owner);
        var table = declarations.GetValueOrDefault(key.Owner)?.Table;
        var signature = key.Close(table?.Writer(method), values);
        Reach(signature.Result);
        foreach(var parameter in signature.Parameters)
        {
            Reach(parameter);
        }

        if(method.IsSupplied || method.DeclaringType?.Assembly.Kind == MistAssemblyKind.Ambient)
        {
            if(key.Arguments.Length > 0)
            {
                throw new UnsupportedConstructException($"supplied generic method {method.Name}");
            }

            supplied.Add(signature);
            return;
        }

        if(TypeClasses.Declaration(key.Owner) is AbstractType)
        {
            if(method.ParametersList.Where((parameter, index) => Passings.Of(parameter, signature.Parameters[index]) != ArgumentPassing.Value).Any())
            {
                throw new UnsupportedConstructException($"a parameter passed by reference on a slot of an abstract ({method.Name})");
            }

            signatures.Add(new SignatureOnly(signature, null));
            return;
        }

        if(method is MemberBody { Origin: Property { Getter.IsAuto: true } property, Modifiers.IsStatic: false })
        {
            var initializer = MemberBody.Initializer(property, key.Owner);
            if(initializer is not null)
            {
                Reach(initializer);
            }

            signatures.Add(new SignatureOnly(signature, initializer));
            return;
        }

        pending.Enqueue(signature);
    }

    private void Reach(IMistType type)
    {
        if(!types.Add(type))
        {
            return;
        }

        if(census is null)
        {
            ReachType(type);
        }
        else
        {
            census.Reach(type);
            census.Attempt(type.FullyQualifiedName, "", StagedCensus.Origin(type), () => ReachType(type));
        }
    }

    private void ReachType(IMistType type)
    {
        var underlying = TypeClasses.Unaliased(type);
        if(!ReferenceEquals(underlying, type))
        {
            Reach(underlying);
            return;
        }

        if(TypeClasses.ArrayElement(type) is { } element)
        {
            Reach(element);
            return;
        }

        if(type is ITupleType tuple)
        {
            foreach(var part in tuple.ElementTypes)
            {
                Reach(part);
            }

            return;
        }

        if(type is FunctionType function)
        {
            Reach(function.ReturnType);
            foreach(var parameter in function.ParameterTypes)
            {
                Reach(parameter);
            }

            return;
        }

        if(TypeClasses.Awaited(type) is { } awaited)
        {
            Reach(awaited);
            return;
        }

        if(ResultTypes.Of(type) is { } result)
        {
            Reach(result.Success);
            Reach(result.Error);
            return;
        }

        if(type is UnionType union)
        {
            foreach(var part in union.Constituents)
            {
                Reach(part);
            }

            return;
        }

        if(ProgramModel.OptionalUnion.IsVoid(type) || TypeClasses.Declaration(type) is not MemberType declaration
            || declaration.IsSupplied || !declaration.Assembly.HasMistSource)
        {
            return;
        }

        foreach(var obstacle in CensusRoots.Obstacles(type, declaration))
        {
            if(census is null)
            {
                throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
            }

            census.Refuse(type.FullyQualifiedName, "", StagedCensus.Origin(type), obstacle);
        }

        if(census is not null && type is not ConstructedType && declaration.TypeParametersList.Count > 0)
        {
            return;
        }

        var table = Table(type, declaration);
        var closed = new ClosedType(type, declaration, table, [], []);
        if(declaration is ClassType { BaseType: { Assembly.Kind: MistAssemblyKind.Ambient } parent } derived)
        {
            Reach(parent);
            closed = closed with { Overrides = [.. overrides?.Invoke(derived) ?? []] };
        }

        declarations.Add(type, closed);
        foreach(var contract in table.Contracts)
        {
            Reach(contract);
        }

        foreach(var field in table.Fields)
        {
            census?.Reach(type, field.Declaration);
            Reach(field.Type);
            if(field.Initializer is { } initializer)
            {
                Reach(initializer);
            }
        }

        if(declaration is AbstractType || table.Base is not null || !table.Contracts.IsEmpty)
        {
            ReachMembers(table);
        }
    }

    private void ReachMembers(MemberTable table)
    {
        foreach(var key in table.Methods)
        {
            Reach(key);
        }
    }

    private MemberTable Table(IMistType type, MemberType declaration)
    {
        if(declaration is AbstractType contract)
        {
            if(contract.TypeParametersList.Count > 0)
            {
                throw new UnsupportedConstructException($"generic abstract {type.Name}");
            }

            if(census is null && (contract.MethodsList.Exists(CensusRoots.UnsupportedSlot)
                || contract.PropertiesList.Exists(property => property.Modifiers.IsStatic)))
            {
                throw new UnsupportedConstructException($"static or generic slot on {type.Name}");
            }

            var slots = census is null
                ? contract.MethodsList.Select(MethodKey.Plain).Concat(MemberTable.Getters(type, contract.PropertiesList, null))
                : CensusRoots.Slots(type, contract, census);
            return new MemberTable(type, null, [], [.. slots], [.. MemberTable.ContractsOf(contract, census)], []);
        }

        if(declaration is not ConcreteType concrete)
        {
            throw new UnsupportedConstructException($"declaration {type.Name}");
        }

        MemberTable? parent = null;
        if(concrete is StructType { BaseType: { } baseType })
        {
            var ancestor = TypeSubstitution.ForReceiver(type as ConstructedType).Apply(baseType, interner: null);
            Reach(ancestor);
            parent = declarations.GetValueOrDefault(ancestor)?.Table ?? throw new UnsupportedConstructException($"base {ancestor.Name}");
            if(parent.Fields.Any(field => !field.Declaration.Modifiers.IsStatic && field.Initializer is not null))
            {
                throw new UnsupportedConstructException($"inherited field initializer on {ancestor.Name}");
            }
        }

        return MemberTable.Create(type, concrete, parent, MemberTable.Answers(type, concrete, parent, census), census, values);
    }
}