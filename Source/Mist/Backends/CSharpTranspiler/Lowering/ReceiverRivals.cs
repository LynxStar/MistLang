using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether C#, resolving a default's call or index on <c>this</c> again among a struct's members, could take one the
/// abstract does not show. Such a member shares the name and has a signature the bound member's own type does not declare.
/// So could a member of another abstract the default sees, which C# ranks by where it is declared only in the interface.
/// A rival is ruled out only where no conversion can bring the call to it, or where the bound member takes every argument as it
/// stands, since a wrong answer that way runs a member Mist did not bind.
/// </summary>
internal static class ReceiverRivals
{
    private enum Kind
    {
        Other,
        Text,
        Truth,
        Number,
    }

    private static readonly Dictionary<string, Kind> Kinds = new(StringComparer.Ordinal)
    {
        [WellKnownTypes.String.FullyQualifiedName] = Kind.Text,
        [WellKnownTypes.Boolean.FullyQualifiedName] = Kind.Truth,
        [WellKnownTypes.Char.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.SByte.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Byte.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Int16.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.UInt16.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Int32.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.UInt32.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Int64.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.UInt64.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Single.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Double.FullyQualifiedName] = Kind.Number,
        [WellKnownTypes.Decimal.FullyQualifiedName] = Kind.Number,
    };

    public static bool Any(StructType structure, IMistType closing, Method selected, IReadOnlyList<Expression> arguments)
    {
        var slot = selected.SourceDeclaration ?? selected;
        var reached = ConformanceAnalyzer.ReachedTypes([closing], interner: null, structure).ToList();
        var substitution = Reaching(reached, slot.DeclaringType);
        var types = arguments.Select(argument => Emitted(argument, substitution)).ToList();
        var seen = reached.Exists(other => !ReferenceEquals(other.Abstract, slot.DeclaringType) && other.Abstract.MethodsList.Exists(member =>
            Competes(slot, member, slot.Name, types, other.Substitution) && !InterfaceHiding.SameMethodSignature(slot, substitution, member, other.Substitution)));
        if(seen)
        {
            return true;
        }

        var answer = QualifiedCall.Answering(structure, selected, closing);
        var named = answer is { ImplementedClosing: not null } or { DeclaringType: AbstractType };
        if(named || (!Hides(slot) && Exactly(types, slot.ParametersList, substitution)))
        {
            return false;
        }

        var name = answer?.Name ?? slot.Name;
        var shown = slot.DeclaringType?.MethodsList ?? [];
        return Methods(structure, slot).Any(candidate => !ReferenceEquals(candidate.Method, answer)
            && Competes(slot, candidate.Method, name, types, candidate.Substitution)
            && !shown.Exists(member => InterfaceHiding.SameMethodSignature(member, substitution, candidate.Method, candidate.Substitution)));
    }

    public static bool Any(StructType structure, IMistType closing, IndexExpression access)
    {
        if((access.Indexer ?? access.FromEnd?.Indexer ?? access.Slice?.Indexer) is not { } selected)
        {
            return false;
        }

        var chain = ConformanceAnalyzer.ReceiverChain(structure).ToList();
        if(access.FromEnd is { Count.Name: not "Length" } && chain.Exists(link => link.Type.PropertiesList.Exists(property => property.Name == "Length")))
        {
            return true;
        }

        var reached = ConformanceAnalyzer.ReachedTypes([closing], interner: null, structure).ToList();
        var substitution = Reaching(reached, selected.DeclaringType);
        var types = new List<IMistType?> { Emitted(access.Index, substitution) };
        if(reached.Exists(other => !ReferenceEquals(other.Abstract, selected.DeclaringType) && other.Abstract.IndexersList.Exists(member =>
            Takes(types, member.ParametersList, other.Substitution) && !SlotSignatures.Answers(selected, member, substitution, other.Substitution, interner: null))))
        {
            return true;
        }

        var shown = selected.DeclaringType?.IndexersList ?? [];
        return !Exactly(types, selected.ParametersList, substitution) && chain.Exists(link => link.Type.IndexersList.Exists(candidate =>
            Takes(types, candidate.ParametersList, link.Substitution)
            && !shown.Exists(member => SlotSignatures.Answers(member, candidate, substitution, link.Substitution, interner: null))));
    }

    private static IEnumerable<(Method Method, TypeSubstitution Substitution)> Methods(StructType structure, Method slot)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(structure).ToList();
        var declared = chain.SelectMany(link => link.Type.MethodsList
            .Where(method => method.ImplementedClosing is null).Select(method => (method, link.Substitution)));
        var defaults = chain.SelectMany(link => ConformanceAnalyzer.ReachedTypes(link.Type.BaseAbstractTypes, interner: null, link.Type, link.Substitution))
            .Where(reached => !ReferenceEquals(reached.Abstract, slot.DeclaringType))
            .SelectMany(reached => reached.Abstract.MethodsList
                .Where(method => method is { Body: not null, Modifiers.IsStatic: false }).Select(method => (method, reached.Substitution)));

        return declared.Concat(defaults);
    }

    private static TypeSubstitution Reaching(List<(IMistType Type, AbstractType Abstract, TypeSubstitution Substitution)> reached, IMistType? owner)
    {
        return reached.Find(each => ReferenceEquals(each.Abstract, owner)).Substitution ?? TypeSubstitution.Empty;
    }

    private static bool Competes(Method slot, Method candidate, string name, List<IMistType?> types, TypeSubstitution substitution)
    {
        return candidate.Name == name
            && !(candidate.TypeParametersList.Count == 0 && slot.TypeParametersList.Exists(parameter => !parameter.IsDependent))
            && (Hides(slot) || Hides(candidate) || Takes(types, candidate.ParametersList, substitution));
    }

    private static bool Hides(Method method)
    {
        return method.ContextBindingsList.Count > 0 || method.TypeParametersList.Exists(parameter => parameter.IsDependent || parameter.IsPack);
    }

    private static bool Exactly(List<IMistType?> types, List<Parameter> parameters, TypeSubstitution substitution)
    {
        return types.Count == parameters.Count && types.Zip(parameters).All(pair => pair is { First: { } type, Second.IsFlattened: false }
            && (KindOf(type) is Kind.Text or Kind.Truth || type.FullyQualifiedName == WellKnownTypes.Int32.FullyQualifiedName)
            && ReferenceEquals(type, BodyEmitter.Unaliased(substitution.Apply(pair.Second.Type, interner: null))));
    }

    private static bool Takes(List<IMistType?> types, List<Parameter> parameters, TypeSubstitution substitution)
    {
        return parameters.Exists(parameter => parameter.IsFlattened)
            || (types.Count == parameters.Count && types.Zip(parameters).All(pair =>
                Converts(pair.First, BodyEmitter.Unaliased(substitution.Apply(pair.Second.Type, interner: null)))));
    }

    private static bool Converts(IMistType? from, IMistType to)
    {
        return from is null || KindOf(to) is Kind.Other || (from is not TypeParameter && KindOf(from) is var kind && (kind is Kind.Other || kind == KindOf(to)));
    }

    private static IMistType? Emitted(Expression argument, TypeSubstitution substitution)
    {
        var declared = BodyEmitter.Unaliased(substitution.Apply(argument.Type, interner: null));
        var written = argument is ImplicitConversionExpression conversion ? Emitted(conversion.Operand, substitution) : declared;
        return written is not null && (written is TypeParameter ? ReferenceEquals(written, declared) : KindOf(written) is not Kind.Other && KindOf(written) == KindOf(declared))
            ? written : null;
    }

    public static bool IsScalar(IMistType type)
    {
        return KindOf(BodyEmitter.Unaliased(type)) is not Kind.Other;
    }

    private static Kind KindOf(IMistType type)
    {
        return Kinds.GetValueOrDefault(type.FullyQualifiedName);
    }
}