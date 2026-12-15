using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeNameEmitter
{
    private static string EmitConstructed(ConstructedType constructed)
    {
        if(SlotLift.Erased(constructed) is { } erased)
        {
            return Emit(erased);
        }

        if(constructed.Enclosing is { } enclosing)
        {
            return EmitNested(constructed, enclosing);
        }

        if(ClrProjection.Name(constructed.Definition) is { } projected)
        {
            return $"{projected}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(LengthErasure.Emit(constructed, Emit) is { } lengthIndexed)
        {
            return lengthIndexed;
        }

        if(TaskProjection.Emit(constructed, Emit) is { } task)
        {
            return task;
        }

        // A construction reaching `unknown` anywhere in its arguments is spelled `dynamic`, NOT
        // `Definition<object, ...>`. Mist admits `MyList<int>` where `MyList<unknown>` is expected
        // because unknown is the top type, and C# class generics are invariant, so the `object`
        // spelling is a type Roslyn refuses to convert into. `dynamic` erases to object with the
        // conversion allowed and dispatches members against the runtime type instead -- which is why
        // the member filtering that makes this sound is a COMPILE-TIME guarantee with nothing
        // enforcing it downstream. A BARE unknown is unaffected and stays `object`.
        // A closing whose dependent slot holds unknown is spelled as the nominal base when it has one, written so
        // or as a member's type reached through such a closing carries it, whose slot has no carrier type to name.
        if(SlotBases.Answered(constructed) is { } based)
        {
            return SlotBases.Spelled(based);
        }

        if(ContainsUnknown(constructed) || ReachesUnknownValue(constructed))
        {
            return "dynamic";
        }

        if(constructed.Definition is ConcreteType { IsIntrinsic: true } intrinsic && ClrSpelling.Spelling(intrinsic) is { } substituted)
        {
            return $"{substituted}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(UnionSpecialization.NameOf(constructed) is { } specializedName)
        {
            return SpellSpecialization(constructed, specializedName, Spelled(constructed, anchorsOnly: true));
        }

        // A variadic construction names the SPECIALIZATION its arity asks for, with the pack
        // spliced into the argument list: C# has no pack, so `Box<[int, string]>` is
        // `Box_2<int, string>` and the declaration it names was emitted for that width alone --
        // unless the family is emitted per instantiation, asked first, which has no per-arity one.
        if(MonomorphReference.Emit(constructed, Emit,
            constructed.Definition is DeclaredType { DeclaringType: DeclaredType owner } ? Qualified(owner) : null) is { } specialized)
        {
            return specialized;
        }

        var baseName = MistType.StripArity(constructed.Definition.Name);
        var args = Spelled(constructed);

        return Qualify(constructed.Definition, baseName, args.Count == 0 ? "" : $"<{string.Join(", ", args)}>");
    }

    /// <summary>
    /// The C# type arguments of a construction: every argument but those of value-routed slots, which
    /// the instance or the call carries instead (<see cref="SlotRoutes"/>).
    /// </summary>
    private static List<string> Spelled(ConstructedType constructed, bool anchorsOnly = false)
    {
        var spelled = new List<string>();
        var whole = spellingCase || SlotAnchors.Whole(constructed);
        spellingCase = false;

        for(var ordinal = 0; ordinal < constructed.TypeArguments.Count; ordinal++)
        {
            if(SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is { } slot)
            {
                if(SlotRoutes.IsAnchored(slot))
                {
                    spelled.Add(whole ? SlotAnchors.Canonical(slot) : SlotAnchors.Carrier(slot, constructed.TypeArguments[ordinal]));
                }
            }
            else if(!anchorsOnly)
            {
                spelled.Add(EmitArgument(constructed.Definition, ordinal, constructed.TypeArguments[ordinal]));
            }
        }

        return spelled;
    }

    /// <summary>
    /// A struct whose slots are anchored is a C# type per refinement, and so is a tuple or function type holding one, while
    /// a box or a union carrier holds every refinement of the type as one. Where a value is erased so, each such closing
    /// it holds through tuples and function types is spelled with its slots' whole-domain carriers: a value is re-encoded
    /// to that spelling where it is erased, and a test names it and re-encodes what it binds.
    /// </summary>
    public static bool IsWholeCase(IMistType constituent)
    {
        return Unaliased(Closed(constituent)) is ConstructedType { Definition: MemberType definition } closing
            && SlotAnchors.Viewed(definition)
            && (!UnionSpecialization.Specializes(definition) || UnionSpecialization.NameOf(closing) is not null);
    }

    public static bool ErasesDifferently(IMistType type)
    {
        if(!HoldsWholeCase(type))
        {
            return false;
        }

        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return Emit(type) != EmitErased(type);
    }

    private static bool HoldsWholeCase(IMistType type)
    {
        return Unaliased(Closed(type)) switch
        {
            RefinedType refined => HoldsWholeCase(refined.BaseType),
            ConstructedType => IsWholeCase(type),
            ITupleType tuple => Expand(tuple.ElementTypes).Any(HoldsWholeCase),
            FunctionType function => Expand(function.ParameterTypes).Append(function.ReturnType).Any(HoldsWholeCase),
            _ => false,
        };
    }

    public static string EmitErased(IMistType type)
    {
        using var scope = Erasing();
        return Emit(type);
    }

    public static string EmitOptionalErased(IMistType type)
    {
        using var scope = Erasing();
        return EmitOptional(type);
    }

    public static IDisposable Erasing()
    {
        var outer = erasing;
        erasing = true;
        return new ErasingScope(outer);
    }

    private static string EmitErasedConstructed(ConstructedType constructed)
    {
        spellingCase = IsWholeCase(constructed);
        erasing = false;

        try
        {
            return EmitConstructed(constructed);
        }
        finally
        {
            spellingCase = false;
            erasing = true;
        }
    }

    private static string Unerased(Func<string> spell)
    {
        erasing = false;

        try
        {
            return spell();
        }
        finally
        {
            erasing = true;
        }
    }

    public static string EmitView(ConstructedType closing)
    {
        if(UnionSpecialization.NameOf(closing) is { } specializedName)
        {
            return SpellSpecialization(closing, specializedName, [], suffix: SlotAnchors.Stored);
        }

        var args = new List<string>();

        for(var ordinal = 0; ordinal < closing.TypeArguments.Count; ordinal++)
        {
            if(!IsValueRouted(closing.Definition, ordinal))
            {
                args.Add(EmitArgument(closing.Definition, ordinal, closing.TypeArguments[ordinal]));
            }
        }

        var name = SlotAnchors.ViewName((MemberType)closing.Definition);
        return Qualify(closing.Definition, name, args.Count == 0 ? "" : $"<{string.Join(", ", args)}>");
    }

    private static bool IsValueRouted(IMistType definition, int ordinal)
    {
        return definition is IHasTypeParameters generic
            && ordinal < generic.TypeParametersList.Count
            && SlotRoutes.IsValueRouted(generic.TypeParametersList[ordinal]);
    }

    private static string Qualify(IMistType definition, string name, string arguments)
    {
        if(definition is MemberType { DeclaringType: MemberType declaring })
        {
            return $"{Qualified(declaring)}.{IdentifierSpelling.Of(name)}{arguments}";
        }

        return definition is DeclaredType declared
            ? TypeNames.Of(declared.NamespaceName, name) + arguments
            : IdentifierSpelling.Of(name) + arguments
            ;
    }

    /// <summary>
    /// An enclosing that spells <c>dynamic</c> has no members to name, so the nested type is
    /// <c>dynamic</c> with it.
    /// </summary>
    private static string EmitNested(ConstructedType nested, ConstructedType enclosing)
    {
        if(ArrayEnumeration.Emit(nested, Emit) is { } enumerator)
        {
            return enumerator;
        }

        var outer = Emit(enclosing);

        if(outer == "dynamic")
        {
            return outer;
        }

        if(UnionSpecialization.NameOf(nested) is { } specialized)
        {
            return SpellSpecialization(nested, specialized, Spelled(nested, anchorsOnly: true), outer);
        }

        if(MonomorphReference.Emit(nested, Emit, outer) is { } monomorph)
        {
            return monomorph;
        }

        var segment = IdentifierSpelling.Of(MistType.StripArity(nested.Definition.Name));
        var args = Spelled(nested);

        return args.Count == 0 ? $"{outer}.{segment}" : $"{outer}.{segment}<{string.Join(", ", args)}>";
    }

    private static string SpellSpecialization(
        ConstructedType instance, string name, IReadOnlyList<string> arguments, string? outer = null, string suffix = "")
    {
        var args = arguments.Count == 0 ? "" : $"<{string.Join(", ", arguments)}>";
        if(NestedUnionPlacement.For(instance) is { } placement)
        {
            var container = placement.Construction is { } closing ? Emit(closing) : Qualified(placement.Owner);
            return $"{container}.{placement.Name}{suffix}{args}";
        }

        return outer is null ? Qualify(instance.Definition, name + suffix, args) : $"{outer}.{IdentifierSpelling.Of(name + suffix)}{args}";
    }

    /// <summary>
    /// The one position where a lifted value is spelled as its CARRIER rather than its domain: the
    /// value is what the construction is identified BY, so erasing it would make two fixed buffers of
    /// different lengths one C# type. Array is handled before this and never reaches it.
    /// </summary>
    internal static string EmitArgument(IMistType definition, int ordinal, IMistType argument)
    {
        return definition is IHasTypeParameters generic
            && ordinal < generic.TypeParametersList.Count
            && DependentCarrierNames.SlotCarrier(generic.TypeParametersList[ordinal], argument) is { } carrier
                ? TypeNames.Of("", carrier)
                : Emit(argument);
    }
}