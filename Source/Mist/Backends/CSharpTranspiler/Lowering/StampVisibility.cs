using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where a stamped default can be registered. The generated registrar sits at the top level, so it can
/// name only types whose every declaring link is public or internal and whose enclosing generics are closed; a
/// type behind a private or protected link, or nested in a generic still open, is registered instead by a body
/// that both mentions it and lies inside the domain of every link that hides it (<see cref="MemberAccess"/>), because only there could the source have named
/// it. A body whose enclosing type the emitter does not track, an accessor's, is trusted on its mention
/// alone for the same reason. Such a body also has to spell the type (<see cref="Spells"/>): one that derives from a
/// generic declaring type, or an extension of one, names it through its own closing of that type, never by that type's parameters. A type emitted
/// once per closing hides a nested type of one copy from every other, so each copy registers what it can name
/// (<see cref="UnionSpecialization.CanName"/>).
/// </summary>
internal static class StampVisibility
{
    public static bool Nameable(IMistType type)
    {
        return Hidden(type).Count == 0;
    }

    public static bool Registrable(IMistType type)
    {
        return Hidden(type, stamped: true).Count == 0;
    }

    public static bool Readable(SlotCapture capture)
    {
        return BodyWalker.DescendantsAndSelf(capture.Initializer).All(node => node switch
        {
            LocalReferenceExpression or ThisExpression or PropertyReferenceExpression => false,
            FieldReferenceExpression { Field: var field } => field.Modifiers.IsStatic && Readable(field.Modifiers, field.DeclaringType)
                && field.DeclaringType is { TypeParametersList.Count: 0 },
            MemberAccessExpression { Member: FieldResult { Field: var field } } => Readable(field.Modifiers, field.DeclaringType),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => Readable(property.Modifiers, property.DeclaringType),
            TypeReferenceExpression reference => Nameable(reference.ReferencedType) && TypeParameterReach.Collect(reference.ReferencedType).Count == 0,
            _ => true,
        });
    }

    private static bool Readable(MemberModifiers modifiers, IMistType? declaring)
    {
        return modifiers.Accessibility is not (Accessibility.Private or Accessibility.Protected) && (declaring is null || Nameable(declaring));
    }

    public static IReadOnlyList<DeclaredType> Hidden(IMistType type, bool stamped = false)
    {
        var found = new List<DeclaredType>();
        Collect(type, found, new HashSet<IMistType>(ReferenceEqualityComparer.Instance), stamped);
        return found;
    }

    public static HashSet<DeclaredType> Mentioned(object body)
    {
        var found = new List<DeclaredType>();
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        foreach(var expression in BodyWalker.DescendantsAndSelf(body).OfType<Expression>())
        {
            Collect(expression.Type, found, seen, stamped: true);

            var arguments = expression switch
            {
                MemberAccessExpression access => access.TypeArguments,
                MethodReferenceExpression reference => reference.TypeArguments,
                _ => [],
            };

            foreach(var argument in arguments)
            {
                Collect(argument, found, seen, stamped: true);
            }
        }

        return new HashSet<DeclaredType>(found, ReferenceEqualityComparer.Instance);
    }

    public static bool Registers(object body, HashSet<DeclaredType> mentioned, IMistType? enclosing, IMistType type)
    {
        var place = enclosing ?? FieldReceiver.Emitting;
        return Hidden(type, stamped: true) is var parts && parts.Any(mentioned.Contains) && parts.All(part => Reaches(enclosing, part) && ReadsSlots(place, part)) && Spells(place, body, type)
            && (place is null || Owner(place) is not { } owner || UnionSpecialization.CanName(type, owner));
    }

    public static bool Spells(IMistType? enclosing, object body, IMistType type)
    {
        return TypeParameterReach.Spelled(type).All(parameter => parameter.DeclaringMethod is { } method
            ? ReferenceEquals(method.Body, body)
            : ReceiverSpelling.Extension?.TypeParametersList.Contains(parameter) == true || Declares(Owner(enclosing), parameter));
    }

    private static bool ReadsSlots(IMistType? place, DeclaredType part)
    {
        return place is null || !Nameable(part) || SlotRoutes.ValueRouted(part).All(slot => Declares(Owner(place), slot));
    }

    private static bool Declares(MistType? owner, TypeParameter parameter)
    {
        for(var link = owner; link is not null; link = link.DeclaringType)
        {
            if(link is MemberType generic && generic.TypeParametersList.Contains(parameter))
            {
                return true;
            }
        }

        return false;
    }

    private static MistType? Owner(IMistType? enclosing)
    {
        return enclosing is ConstructedType { Definition: MistType definition } ? definition : enclosing as MistType;
    }

    public static bool Reaches(IMistType? enclosing, DeclaredType hidden)
    {
        if(enclosing is null)
        {
            return true;
        }

        var owner = Owner(enclosing);

        for(MistType? link = hidden; link is not null; link = link.DeclaringType)
        {
            if(Hides(link) && Level(link) is { } accessibility
                && (link.DeclaringType is not { } declaring || !MemberAccess.Admits(owner, assembly: null, accessibility, declaring)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Hides(MistType type)
    {
        return Level(type) is Accessibility.Private or Accessibility.Protected;
    }

    private static Accessibility? Level(MistType type)
    {
        return type switch
        {
            ConcreteType concrete => concrete.Modifiers.Accessibility,
            EnumType member => member.Modifiers.Accessibility,
            _ => null,
        };
    }

    private static void Collect(IMistType type, List<DeclaredType> found, HashSet<IMistType> seen, bool stamped)
    {
        if(!seen.Add(type))
        {
            return;
        }

        switch(type)
        {
            case ConstructedType constructed:
                if(constructed.Definition is DeclaredType definition and (ConcreteType or EnumType))
                {
                    CollectDeclaration(definition, constructed.Enclosing, found, stamped);
                }

                constructed.TypeArguments.ToList().ForEach(argument => Collect(argument, found, seen, stamped));

                if(constructed.Enclosing is { } enclosing)
                {
                    Collect(enclosing, found, seen, stamped);
                }

                break;

            case ITupleType tuple:
                tuple.ElementTypes.ToList().ForEach(element => Collect(element, found, seen, stamped));
                break;

            case TypeAlias { AliasedType: { } aliased }:
                Collect(aliased, found, seen, stamped);
                break;

            case DeclaredType declaration and (ConcreteType or EnumType):
                CollectDeclaration(declaration, enclosing: null, found, stamped);
                break;
        }
    }

    private static void CollectDeclaration(DeclaredType declaration, IMistType? enclosing, List<DeclaredType> found, bool stamped)
    {
        var isHidden = (enclosing is null ? TypeParameterReach.Spelled(declaration) : TypeParameterReach.Carried(enclosing)).Count > 0
            || (stamped && enclosing is null && ClosingWitnesses.IsPassedToCopy(declaration));

        for(MistType? link = declaration; link is not null && !isHidden; link = link.DeclaringType)
        {
            isHidden = Hides(link);
        }

        if(isHidden && !found.Contains(declaration))
        {
            found.Add(declaration);
        }
    }
}