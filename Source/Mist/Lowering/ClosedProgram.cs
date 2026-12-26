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

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer);

internal sealed record SignatureOnly(ClosedSignature Signature, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, MemberType Declaration, MemberTable Table,
    ImmutableArray<ClosedMember> Members, ImmutableArray<SignatureOnly> Signatures)
{
    public ImmutableArray<ClosedField> Fields => Table.Fields;
}

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);

internal sealed class CloseDeclarations(Func<ClosedSignature, LoweredBody> lower)
{
    private readonly HashSet<IMistType> types = new(Defaultability.ClosingComparer);
    private readonly Dictionary<IMistType, ClosedType> declarations = new(Defaultability.ClosingComparer);
    private readonly List<SignatureOnly> signatures = [];
    private readonly HashSet<MethodKey> methods = [];
    private readonly Queue<ClosedSignature> pending = new();
    private readonly List<ClosedSignature> supplied = [];
    private readonly List<ClosedMember> members = [];

    public static ClosedProgram Build(MistAssembly project, AnalysisHandoff analysis)
    {
        var entry = EntryPointSelection.Of(project) switch
        {
            EntryPointSelection.Main main => project.EntryPoints.Single(method => method.DeclaringType?.FullyQualifiedName == main.Class),
            EntryPointSelection.None => null,
            _ => throw new UnsupportedConstructException("top-level statements or an unresolved entry point"),
        };

        if(project.CompilationUnits.Any(unit => unit.Extensions.Count > 0))
        {
            throw new UnsupportedConstructException("extension blocks");
        }

        var closure = new CloseDeclarations(signature =>
            BodyLowering.Lower(analysis.Request(signature.Key.Declaration, signature.Closing) with
            {
                Receiver = signature.Key.Owner,
                Writer = signature.Writer,
            }));
        return closure.From(entry, project.CompilationUnits.SelectMany(unit => unit.Types));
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
            if(root is not MemberType type)
            {
                throw new UnsupportedConstructException($"declaration {root.GetType().Name} {root.Name}");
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
            var body = lower(signature);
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

        var method = key.Declaration;
        if(method.TypeParametersList.Count != key.Arguments.Length)
        {
            throw new UnsupportedConstructException($"open method {method.Name}");
        }

        Reach(key.Owner);
        var table = declarations.GetValueOrDefault(key.Owner)?.Table;
        var signature = key.Close(table?.Writer(method));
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

        var obstacle = declaration switch
        {
            { TypeParametersList.Count: > 0 } when type is not ConstructedType => "open generic type",
            ClassType { BaseType: not null } => "class inheritance",
            StructType { IsRef: true } => "ref struct",
            ConcreteType { IsOwned: true } => "owned type",
            AbstractType { OperatorsList.Count: > 0 } => "abstract operator",
            { IndexersList.Count: > 0 } => "indexer",
            { CastOperatorsList.Count: > 0 } => "declared operator",
            { NestedTypes.Count: > 0 } => "nested type",
            _ => null,
        };
        if(obstacle is not null)
        {
            throw new UnsupportedConstructException($"{obstacle} on {type.Name}");
        }

        var table = Table(type, declaration);
        declarations.Add(type, new ClosedType(type, declaration, table, [], []));
        foreach(var contract in table.Contracts)
        {
            Reach(contract);
        }

        foreach(var field in table.Fields)
        {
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

            if(contract.MethodsList.Exists(method => method.Modifiers.IsStatic || method.TypeParametersList.Count > 0)
                || contract.PropertiesList.Exists(property => property.Modifiers.IsStatic))
            {
                throw new UnsupportedConstructException($"static or generic slot on {type.Name}");
            }

            var slots = contract.MethodsList.Select(MethodKey.Plain).Concat(contract.PropertiesList.Select(property => MemberBody.Getter(property, type)));
            return new MemberTable(type, null, [], [.. slots], [.. MemberTable.ContractsOf(contract)], []);
        }

        if(declaration is not ConcreteType concrete)
        {
            throw new UnsupportedConstructException($"declaration {type.Name}");
        }

        MemberTable? parent = null;
        if(concrete.BaseType is { } baseType)
        {
            var ancestor = TypeSubstitution.ForReceiver(type as ConstructedType).Apply(baseType, interner: null);
            Reach(ancestor);
            parent = declarations.GetValueOrDefault(ancestor)?.Table ?? throw new UnsupportedConstructException($"base {ancestor.Name}");
            if(parent.Fields.Any(field => !field.Declaration.Modifiers.IsStatic && field.Initializer is not null))
            {
                throw new UnsupportedConstructException($"inherited field initializer on {ancestor.Name}");
            }
        }

        return MemberTable.Create(type, concrete, parent, MemberTable.Answers(type, concrete, parent));
    }
}