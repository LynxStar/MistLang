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
    /// <summary>
    /// Whether a finished plan has a copy .NET cannot hold. Placing a nested copy, telling overloads apart and keeping tuple
    /// element names lengthen a name after <see cref="Discover"/> has judged it. .NET counts the namespace of a type that is not
    /// nested as part of its name.
    /// </summary>
    public static bool RefusesNames(ProgramModelClass model, DiagnosticBag diagnostics)
    {
        if(active is not { } plan)
        {
            return false;
        }

        var limit = new NameLimit(model, diagnostics, plan.types);
        foreach(var instance in plan.types.Values.SelectMany(instances => instances))
        {
            var definition = (MemberType)instance.Definition;
            if(!CopyNameLength.Fits(NestedUnionPlacement.For(instance)?.Name ?? $"{Prefix(definition)}{Name(instance)}")
                && limit.Writes(definition, instance.Enclosing))
            {
                limit.Report(definition, definition.TypeParametersList, instance.TypeArguments, TypeSubstitution.Empty);
                return true;
            }
        }

        foreach(var (method, arguments) in plan.methods.SelectMany(entry => entry.Value.Select(arguments => (entry.Key, arguments))))
        {
            if(!CopyNameLength.Fits(Name(method, arguments)) && limit.Writes(method, null))
            {
                limit.Report(method, ParametersOf(method), arguments, TypeSubstitution.Empty);
                return true;
            }
        }

        return false;
    }

    private static string Prefix(MemberType definition)
    {
        return definition is { DeclaringType: null, NamespaceName: { Length: > 0 } space } ? $"{space}." : "";
    }

    private sealed class NameLimit(ProgramModelClass model, DiagnosticBag diagnostics, Dictionary<MemberType, List<ConstructedType>> types)
    {
        private sealed record Deferred(IHasTypeParameters Declaration, ConstructedType? Enclosing, IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments);

        private readonly List<Deferred> deferred = [];

        public bool IsPassed { get; private set; }

        public bool Writes(IHasTypeParameters declaration, ConstructedType? enclosing)
        {
            var method = declaration as Method;
            var owner = method is null ? ((MemberType)declaration).DeclaringType : method.DeclaringType;
            for(; owner is not null; owner = owner.DeclaringType)
            {
                if(owner is not MemberType type || !types.TryGetValue(type, out var receivers))
                {
                    continue;
                }

                var scope = method is null ? SpecializationPath(enclosing, types) : null;
                return receivers.Exists(receiver => (scope is null || SpecializationPath(receiver, types) == scope)
                    && Writes(type, receiver.Enclosing)
                    && (method is null || method.EnclosingConditions.Count == 0
                        || OverloadResolution.AdmitsConstraintOverload(method, TypeSubstitution.ForReceiver(receiver), new())));
            }

            return true;
        }

        public bool RefusesDeferred()
        {
            foreach(var (declaration, enclosing, parameters, arguments) in deferred)
            {
                if(Writes(declaration, enclosing))
                {
                    Report(declaration, parameters, arguments, TypeSubstitution.Empty);
                    return true;
                }
            }

            return false;
        }

        public bool Refuses(ConstructedType closed)
        {
            return Refuses(closed, TypeSubstitution.Empty, isSettled: true, _ => true);
        }

        public bool Refuses(Method method, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> closed)
        {
            return Refuses(method, parameters, closed, TypeSubstitution.Empty, isSettled: true, _ => true);
        }

        public bool Refuses(ConstructedType written, TypeSubstitution closing, bool isSettled, Func<ConstructedType, bool> isCopy)
        {
            return written.Definition is MemberType definition
                && Refuses(definition, $"{Prefix(definition)}{MistType.StripArity(definition.Name)}", definition.TypeParametersList, written.TypeArguments, closing, isSettled,
                    _ => closing.Apply(written, interner: null) is ConstructedType closed && isCopy(closed), written);
        }

        public bool Refuses(
            Method method, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> written, TypeSubstitution closing, bool isSettled,
            Func<IReadOnlyList<IMistType>, bool> isCopy)
        {
            return Refuses(method, method.Name, parameters, written, closing, isSettled, isCopy);
        }

        public void Report(IHasTypeParameters declaration, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> written, TypeSubstitution closing)
        {
            var (parameter, argument) = parameters.Zip(written)
                .MaxBy(pair => pair.Second is TypeParameter ? -1 : CopyNameLength.Of("", [pair.First], [pair.Second], closing).Least);
            new SpecializationUse(declaration, written, parameter, argument).Report(model, diagnostics, BackendDiagnostics.UnboundedSpecialization);
            IsPassed = true;
        }

        private bool Refuses(
            IHasTypeParameters declaration, string name, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> written, TypeSubstitution closing,
            bool isSettled, Func<IReadOnlyList<IMistType>, bool> isCopy, ConstructedType? construction = null)
        {
            var length = CopyNameLength.Of(name, parameters, written, closing);
            if(IsPassed || length.Most <= CopyNameLength.Limit)
            {
                return IsPassed;
            }

            if(!isSettled || length.Least <= CopyNameLength.Limit)
            {
                var closed = written.Select(argument => closing.Apply(argument, interner: null)).ToList();
                if(!isCopy(closed) || CopyNameLength.Fits(Name(name, Normalized(parameters, Unnamed(closed)))))
                {
                    return false;
                }
            }

            var enclosing = construction?.Definition is MemberType { DeclaringType: not null }
                ? (closing.Apply(construction, interner: null) as ConstructedType)?.Enclosing
                : null;
            if(!Writes(declaration, enclosing))
            {
                // Only admission supplies the closed arguments. A speculative substitution can still leave the copy open.
                if(ReferenceEquals(closing, TypeSubstitution.Empty))
                {
                    deferred.Add(new Deferred(declaration, enclosing, parameters, written));
                }

                return false;
            }

            Report(declaration, parameters, written, closing);
            return true;
        }
    }
}