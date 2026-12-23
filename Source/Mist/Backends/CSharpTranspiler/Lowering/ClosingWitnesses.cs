using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters take a closing witness, decided once over the whole program (runtime-dependent-values design,
/// <em>Identity by value: a closing as a type argument</em>): a parameter <see cref="SlotSensitivity"/> marks for a
/// reason a description answers, that some closing in the program fills with a carried union or a type mentioning a closing
/// of a value-routed type or a parameter that takes a witness itself, to a fixed point. An abstract's method slot and every
/// method answering it take one together, because C# matches an implementation to its interface member by signature.
/// The witness travels as the value-routed slots do: a method takes it as a hidden leading parameter, a type keeps it
/// in a hidden field set from a hidden constructor parameter, and a static member takes the type's as a hidden
/// parameter. Its runtime is <see cref="Runtime"/>, a closed C# type's description holding the slot values in order, a
/// test and the stamp; two witnesses of one C# type are the same closing exactly when their values are equal. A
/// witnessed type has no constructor a C# constructor constraint could call, so a parameter some closing fills with
/// one, or with a parameter so filled, declares none in C# and builds only through its constructor witness, whose
/// factory supplies the witness.
/// A parameter of a type with static storage that <see cref="LengthClosings"/> finds filled at two lengths of one C#
/// type takes a witness too, and so does each parameter that passes it a length. Its witness holds the lengths apart
/// from the values, because static storage is one per closing and a test does not ask an array's length. A type witnessed
/// only on account of lengths keeps the constructors C# would have without them, <see cref="UnwitnessedConstructor"/>.
/// A struct CLR code zeroed has no witness, and reads the shared one where its argument is an ordinary type. A type
/// whose closing needs a witness of its own carries the <see cref="Mark"/> attribute, by which the runtime tells it
/// apart: a zeroed struct closed with it has lost the values, and no answer would be right. A carried union that holds
/// no value has lost nothing, so its carrier answers with the witness (<see cref="Describe"/>), unless two unions that
/// ask different questions share the carrier.
/// </summary>
internal sealed class ClosingWitnesses : IDisposable
{
    public const string Runtime = "MistClosing";

    private const string Marker = "MistDescribed";

    private const string Describer = "MistDescribes";

    [ThreadStatic]
    private static ClosingWitnesses? current;

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static bool describes;

    private readonly HashSet<TypeParameter> witnessed;

    private readonly HashSet<TypeParameter> factored;

    private readonly HashSet<TypeParameter> sized;

    private readonly HashSet<TypeParameter> plain;

    private readonly HashSet<TypeParameter> plainlyFactored;

    private readonly bool readsZeroed;

    private readonly Lazy<ILookup<string, UnionType>> filling;

    private ClosingWitnesses(
        HashSet<TypeParameter> witnessed, HashSet<TypeParameter> factored, HashSet<TypeParameter> sized, HashSet<TypeParameter> plain,
        HashSet<TypeParameter> plainlyFactored, Func<IEnumerable<IMistType>> arguments)
    {
        this.witnessed = witnessed;
        this.factored = factored;
        this.sized = sized;
        this.plain = plain;
        this.plainlyFactored = plainlyFactored;
        readsZeroed = witnessed.Any(parameter => !plain.Contains(parameter) && parameter is { DeclaringMethod: null, DeclaringType: MemberType owner } && HoldsStruct(owner));
        filling = new Lazy<ILookup<string, UnionType>>(() => arguments().Select(UnknownUnions.Carrier).OfType<UnionType>()
            .Distinct<UnionType>(ReferenceEqualityComparer.Instance).Where(union => TypeParameterReach.Collect(union).Count == 0)
            .ToLookup(UnionCarrierNames.CarrierName, StringComparer.Ordinal));
    }

    private static bool HoldsStruct(MemberType type)
    {
        return type is StructType || type.NestedTypes.OfType<MemberType>().Any(HoldsStruct);
    }

    public static IDisposable Enter(ProgramModelClass model, DiagnosticBag diagnostics)
    {
        var sensitivity = SlotSensitivity.Discover(model);
        sensitivity.Report(SourceBodies.Of(model), SlotSensitivity.SourceDeclared(model), SourceTypes.ExtensionsOf(model), diagnostics);
        var roots = SourceBodies.Of(model).Select(root => root.Root).ToList();
        var closings = SlotSensitivity.Closings(model, roots).ToList();
        var answers = SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0).ToList();
        var valued = Decide(sensitivity, closings, answers);
        var built = Factored(closings, answers, valued);

        var nodes = roots.SelectMany(BodyWalker.DescendantsAndSelf);
        var stackAllocated = nodes.OfType<StackallocExpression>().Select(allocation => allocation.ElementType);
        var sized = Sized(sensitivity, closings, answers, stackAllocated, ClrConstruction.ByTypeValue(nodes));

        if(sized.Count == 0)
        {
            return Enter(valued, built, arguments: arguments);
        }

        IEnumerable<IMistType> arguments()
        {
            return SlotSensitivity.Closings(model, roots).SelectMany(fill => fill.Definition.TypeParametersList.Zip(fill.Arguments))
                .Where(fill => IsWitnessed(fill.First)).Select(fill => fill.Second);
        }

        var witnessed = Decide(sensitivity, closings, answers, sized);
        var factored = Factored(closings, answers, witnessed);
        return Enter(witnessed, factored, sized, witnessed.Where(parameter => !valued.Contains(parameter)), factored.Where(parameter => !built.Contains(parameter)), arguments);
    }

    public static IDisposable Enter(
        IEnumerable<TypeParameter> parameters, IEnumerable<TypeParameter>? factoredParameters = null,
        IEnumerable<TypeParameter>? sizedParameters = null, IEnumerable<TypeParameter>? plainParameters = null,
        IEnumerable<TypeParameter>? plainlyFactoredParameters = null, Func<IEnumerable<IMistType>>? arguments = null)
    {
        current = new ClosingWitnesses(
            new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(factoredParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(sizedParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(plainParameters ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<TypeParameter>(plainlyFactoredParameters ?? [], ReferenceEqualityComparer.Instance), arguments ?? (() => []));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static void Reset()
    {
        used = false;
        describes = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static HashSet<TypeParameter> Decide(
        SlotSensitivity sensitivity,
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IEnumerable<TypeParameter>? sizedParameters = null)
    {
        var needing = Needing(sensitivity);
        var found = new HashSet<TypeParameter>(sizedParameters ?? [], ReferenceEqualityComparer.Instance);
        var fills = closings.Where(fill => !SlotSensitivity.IsClrGeneric(fill.Definition)).ToList();
        var linked = answers.ToList();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    var parameter = definition.TypeParametersList[i];

                    if(!found.Contains(parameter) && needing.Contains(parameter) && !Specialized(parameter)
                        && (Carries(arguments[i], found) || (parameter.ConstraintsList.OfType<ConstructorConstraint>().Any()
                            && Defaultability.DeclarationOf(arguments[i]) is { } built && StoresWitness(built, found))))
                    {
                        changed |= found.Add(parameter);
                    }
                }
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    public static HashSet<TypeParameter> Sized(
        SlotSensitivity sensitivity,
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IEnumerable<IMistType> stackAllocated,
        IEnumerable<ClrConstructed> constructedByClr)
    {
        var every = closings.ToList();
        var fills = every.FindAll(fill => !SlotSensitivity.IsClrGeneric(fill.Definition));
        var linked = answers.ToList();
        var lengths = new LengthClosings(every, linked);
        var found = new HashSet<TypeParameter>(sensitivity.Sensitive.Where(parameter => parameter.DeclaringType is ConcreteType && !Specialized(parameter)
            && sensitivity.ReasonsOf(parameter).Any(reason => reason.Kind == SlotSensitivity.Kind.Static) && lengths.Splits(parameter)), ReferenceEqualityComparer.Instance);

        if(found.Count > 0)
        {
            found.ExceptWith(lengths.Unheld(stackAllocated, constructedByClr));
        }

        var changed = found.Count > 0;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    foreach(var passed in found.Contains(definition.TypeParametersList[i]) ? SlotSensitivity.Parameters(arguments[i]).ToList() : [])
                    {
                        changed |= !Specialized(passed) && lengths.Mentions(passed) && found.Add(passed);
                    }
                }
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    public static HashSet<TypeParameter> Factored(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IReadOnlySet<TypeParameter> witnessedParameters)
    {
        var found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var fills = closings.Where(fill => !SlotSensitivity.IsClrGeneric(fill.Definition)).ToList();
        var linked = answers.ToList();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (definition, arguments) in fills)
            {
                for(var i = 0; i < arguments.Count && i < definition.TypeParametersList.Count; i++)
                {
                    var parameter = definition.TypeParametersList[i];

                    if(!found.Contains(parameter) && parameter.ConstraintsList.OfType<ConstructorConstraint>().Any()
                        && (BodyEmitter.Unaliased(arguments[i]) is TypeParameter forwarded ? found.Contains(forwarded)
                            : Defaultability.DeclarationOf(BodyEmitter.Unaliased(arguments[i])) is { } declaration
                                && (SlotRoutes.ValueRouted(declaration).Count > 0 || StoresWitness(declaration, witnessedParameters)
                                    || ConstructorWitnesses.Stored(declaration).Any(witness => found.Contains(witness.Parameter)))))
                    {
                        changed |= found.Add(parameter);
                    }
                }
            }

            foreach(var (slot, answer) in linked)
            {
                for(var i = 0; i < slot.TypeParametersList.Count && i < answer.TypeParametersList.Count; i++)
                {
                    if(found.Contains(slot.TypeParametersList[i]) || found.Contains(answer.TypeParametersList[i]))
                    {
                        changed |= found.Add(slot.TypeParametersList[i]) | found.Add(answer.TypeParametersList[i]);
                    }
                }
            }
        }

        return found;
    }

    private static bool StoresWitness(MemberType declaration, IReadOnlySet<TypeParameter> witnessedParameters)
    {
        return declaration.TypeParametersList.Any(parameter => !parameter.IsDependent && witnessedParameters.Contains(parameter))
            || (declaration.DeclaringType is MemberType enclosing && StoresWitness(enclosing, witnessedParameters));
    }

    public static bool IsFactored(TypeParameter parameter)
    {
        return current?.factored.Contains(parameter is PackElementType element ? element.Pack : parameter) == true;
    }

    public static bool ClrBuilds(TypeParameter parameter)
    {
        return current?.plainlyFactored.Contains(parameter is PackElementType element ? element.Pack : parameter) == true;
    }

    public static bool NeedsConstructionFactory(MemberType type)
    {
        return SlotRoutes.Carried(type).Count > 0
            || (type is ConcreteType concrete && ConstructorWitnesses.Stored(concrete).Any(witness => IsFactored(witness.Parameter)));
    }

    private static bool Specialized(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is { } method ? UnionSpecialization.Specializes(method) : parameter.DeclaringType is { } owner && UnionSpecialization.Specializes(owner);
    }

    private static HashSet<TypeParameter> Needing(SlotSensitivity sensitivity)
    {
        var needing = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var parameter in sensitivity.Sensitive)
            {
                if(!needing.Contains(parameter) && sensitivity.ReasonsOf(parameter).Any(reason => reason.Kind switch
                {
                    SlotSensitivity.Kind.Test or SlotSensitivity.Kind.Storage or SlotSensitivity.Kind.Static or SlotSensitivity.Kind.Nested => true,
                    SlotSensitivity.Kind.Forwarded or SlotSensitivity.Kind.Answered => needing.Contains(reason.Target!),
                    _ => false,
                }))
                {
                    changed |= needing.Add(parameter);
                }
            }
        }

        return needing;
    }

    public static bool Carries(IMistType type, IReadOnlySet<TypeParameter> witnessedParameters)
    {
        return UnknownUnions.Carrier(type) is not null || SlotSensitivity.RoutedClosings(type).Count > 0
            || SlotSensitivity.Parameters(type).Any(witnessedParameters.Contains);
    }

    public static bool Carries(IMistType type)
    {
        return current is not null && Carries(type, current.witnessed);
    }

    public static bool IsWitnessed(TypeParameter parameter)
    {
        return current?.witnessed.Contains(parameter is PackElementType element ? element.Pack : parameter) == true;
    }

    public static bool HoldsLengths => current?.sized.Count > 0;

    public static IReadOnlyList<TypeParameter> Witnessed(IReadOnlyList<TypeParameter> parameters)
    {
        return current is null ? [] : [.. parameters.Where(parameter => !parameter.IsDependent && IsWitnessed(parameter))];
    }

    public static IReadOnlyList<TypeParameter> Stored(IMistType? type)
    {
        var definition = type is ConstructedType constructed ? constructed.Definition : type;

        if(current is null || definition is not MemberType member)
        {
            return [];
        }

        return [.. member.DeclaringType is ConcreteType enclosing ? Stored(enclosing) : [], .. Witnessed(member.TypeParametersList)];
    }

    public static bool ConstructsPlain(ConcreteType? type)
    {
        return current is { plain.Count: > 0 } && SlotRoutes.Carried(type) is { Count: > 0 } carried && carried.All(current.plain.Contains);
    }

    public static bool IsPlain(TypeParameter parameter)
    {
        return current?.plain.Contains(parameter is PackElementType element ? element.Pack : parameter) == true;
    }

    private static bool ReadsZeroed => current?.readsZeroed == true;

    public static string? Unwitnessed(TypeParameter parameter, MemberType type)
    {
        return IsPlain(parameter) ? type is ConcreteType ? "Plain" : null
            : type is StructType && IsWitnessed(parameter) && ReadsZeroed ? "Zeroed" : null;
    }

    public static string? Mark(MemberType type, ConstructedType? instance)
    {
        return SlotRoutes.ValueRouted(type).Count > 0 || (instance is not null && SlotSensitivity.RoutedClosings(instance).Count > 0) ? Mark(nested: true) : null;
    }

    public static string? Mark(UnionType union)
    {
        return Mark(nested: SlotSensitivity.RoutedClosings(union).Count > 0);
    }

    public static string? Mark(bool nested)
    {
        if(!ReadsZeroed)
        {
            return null;
        }

        used = true;
        return $"[{TypeNames.Attribute(Marker)}({(nested ? "true" : "false")})]";
    }

    public static (string Contract, string Member)? Describe(string carrier)
    {
        if(!ReadsZeroed || current!.filling.Value[carrier].Select(BodyEmitter.ValuelessWitness).Distinct(StringComparer.Ordinal).ToList() is not [{ } witness])
        {
            return null;
        }

        describes = true;
        return (TypeNames.Of(Describer), $"object {TypeNames.Of(Describer)}.Describe() => {witness};");
    }

    public static string Field(TypeParameter parameter)
    {
        return $"{Name(parameter)}{SlotAnchors.Stored}";
    }

    public static string Name(TypeParameter parameter)
    {
        return $"__closing_{DependentCarrierNames.Parameter(parameter)}";
    }

    public static string Type(TypeParameter parameter)
    {
        return Of(DependentCarrierNames.Parameter(parameter));
    }

    public static string Of(string type)
    {
        used = true;
        return $"{TypeNames.Of(Runtime)}<{type}>";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"public sealed class {Runtime}<T> : {TypeNames.Of("System.IEquatable")}<{Runtime}<T>>");

        using(writer.Block())
        {
            writer.WriteLine($"public static readonly {Runtime}<T> Plain = new {Runtime}<T>({TypeNames.Of("System.Array")}.Empty<object>(), static (value, values) => value is T, null);");
            writer.WriteBlankLine();

            if(ReadsZeroed)
            {
                var described = describes ? $"default(T) is {Describer} described ? ({Runtime}<T>)described.Describe() : " : "";
                writer.WriteLine($"public static readonly {Runtime}<T> Zeroed = {described}{Marker}Attribute.On(typeof(T), false) ? null : Plain;");
                writer.WriteBlankLine();
            }

            writer.WriteLine("public readonly object[] Values;");
            writer.WriteBlankLine();

            if(HoldsLengths)
            {
                writer.WriteLine($"public object[] Lengths {{ get; private init; }} = {TypeNames.Of("System.Array")}.Empty<object>();");
                writer.WriteBlankLine();
                writer.WriteLine($"public {Runtime}<T> At(object[] lengths) => new {Runtime}<T>(Values, test, stamp{(HeldUnions.Reenters ? ", enter" : "")}) {{ Lengths = lengths }};");
                writer.WriteBlankLine();
            }

            writer.WriteLine($"private readonly {TypeNames.Of("System.Func")}<object, object[], bool> test;");
            writer.WriteBlankLine();
            writer.WriteLine($"private readonly {TypeNames.Of("System.Func")}<object[], T> stamp;");
            writer.WriteBlankLine();
            var enters = HeldUnions.Reenters;
            var enter = $"{TypeNames.Of("System.Func")}<object, object[], object> enter";
            if(enters)
            {
                writer.WriteLine($"private readonly {enter};");
                writer.WriteBlankLine();
            }

            writer.WriteLine($"public {Runtime}(object[] values, {TypeNames.Of("System.Func")}<object, object[], bool> test, {TypeNames.Of("System.Func")}<object[], T> stamp{(enters ? $", {enter} = null" : "")})");

            using(writer.Block())
            {
                writer.WriteLine("Values = values;");
                writer.WriteLine("this.test = test;");
                writer.WriteLine("this.stamp = stamp;");
                if(enters)
                {
                    writer.WriteLine("this.enter = enter;");
                }
            }

            if(enters)
            {
                writer.WriteBlankLine();
                writer.WriteLine("public object Enter(object value)");

                using(writer.Block())
                {
                    writer.WriteLine("return enter == null ? value : enter(value, Values);");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("public bool Is(object value)");

            using(writer.Block())
            {
                writer.WriteLine("return test(value, Values);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public T Stamp()");

            using(writer.Block())
            {
                writer.WriteLine($"return stamp == null ? {(StorageStamping.Used() ? $"{TypeNames.Of("MistDefault")}<T>.Value" : "default(T)")} : stamp(Values);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public bool Same(object[] values)");

            using(writer.Block())
            {
                writer.WriteLine("if (values.Length != Values.Length)");

                using(writer.Block())
                {
                    writer.WriteLine("return false;");
                }

                writer.WriteBlankLine();
                writer.WriteLine("for (var i = 0; i < Values.Length; i++)");

                using(writer.Block())
                {
                    writer.WriteLine("if (!object.Equals(Values[i], values[i]))");

                    using(writer.Block())
                    {
                        writer.WriteLine("return false;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public bool Equals({Runtime}<T> other)");

            using(writer.Block())
            {
                writer.WriteLine($"return other != null && Same(other.Values){(HoldsLengths ? $" && {TypeNames.Of("System.Linq.Enumerable")}.SequenceEqual(Lengths, other.Lengths)" : "")};");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public override bool Equals(object other)");

            using(writer.Block())
            {
                writer.WriteLine($"return Equals(other as {Runtime}<T>);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public override int GetHashCode()");

            using(writer.Block())
            {
                writer.WriteLine($"var hash = new {TypeNames.Of("System.HashCode")}();");
                writer.WriteBlankLine();
                writer.WriteLine("foreach (var value in Values)");

                using(writer.Block())
                {
                    writer.WriteLine("hash.Add(value);");
                }

                if(HoldsLengths)
                {
                    writer.WriteBlankLine();
                    writer.WriteLine("foreach (var length in Lengths)");

                    using(writer.Block())
                    {
                        writer.WriteLine("hash.Add(length);");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return hash.ToHashCode();");
            }
        }

        if(ReadsZeroed)
        {
            EmitMarker(writer);
        }

        if(describes)
        {
            writer.WriteBlankLine();
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
            writer.WriteLine($"internal interface {Describer}");
            using(writer.Block())
            {
                writer.WriteLine("object Describe();");
            }
        }
    }

    private static void EmitMarker(CSharpWriter writer)
    {
        var type = TypeNames.Of("System.Type");
        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal sealed class {Marker}Attribute : {TypeNames.Of("System.Attribute")}");

        using(writer.Block())
        {
            writer.WriteLine("private readonly bool nested;");
            writer.WriteBlankLine();
            writer.WriteLine($"public {Marker}Attribute(bool nested)");

            using(writer.Block())
            {
                writer.WriteLine("this.nested = nested;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static bool On({type} type, bool inside)");

            using(writer.Block())
            {
                writer.WriteLine("if (type.HasElementType)");

                using(writer.Block())
                {
                    writer.WriteLine("return On(type.GetElementType(), true);");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"foreach (var mark in type.GetCustomAttributes(typeof({Marker}Attribute), false))");

                using(writer.Block())
                {
                    writer.WriteLine($"if (!inside || (({Marker}Attribute)mark).nested)");

                    using(writer.Block())
                    {
                        writer.WriteLine("return true;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("foreach (var argument in type.GetGenericArguments())");

                using(writer.Block())
                {
                    writer.WriteLine("if (On(argument, true))");

                    using(writer.Block())
                    {
                        writer.WriteLine("return true;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return false;");
            }
        }
    }
}