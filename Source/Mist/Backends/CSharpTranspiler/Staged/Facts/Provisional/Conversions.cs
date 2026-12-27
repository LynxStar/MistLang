using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal sealed class Conversions(CloneDerivation clones)
{
    private TypeClass ClassOf(IMistType type)
    {
        return TypeClasses.Of(type, clones, owned: true).Class;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || TypeIdentity.Same(left, right);
    }

    public ConvertKind? Conversion(IMistType from, IMistType to)
    {
        var source = TypeClasses.Unaliased(from);
        var target = TypeClasses.Unaliased(to);
        if(Same(source, target) || (TypeClasses.ArrayElement(source) is { } fromElement
            && TypeClasses.ArrayElement(target) is { } toElement && Same(fromElement, toElement)))
        {
            return ConvertKind.Retype;
        }

        if(TypeClasses.IsNumber(source) && TypeClasses.IsNumber(target)
            && source is MemberType narrow && target is MemberType wide && ConversionRelation.WidensNumerically(narrow.FullyQualifiedName, wide.FullyQualifiedName))
        {
            return ConvertKind.Widen;
        }

        if(target is UnknownType && ClassOf(source) is TypeClass.Primitive or TypeClass.Reference)
        {
            return ConvertKind.Upcast;
        }

        if(TypeClasses.Declaration(source) is MemberType && TypeClasses.Declaration(target) is MemberType
            && ConversionRelation.Inherits(source, target))
        {
            return ConvertKind.Upcast;
        }

        return null;
    }

    public List<(ConvertKind Kind, IMistType To)>? Route(IMistType from, IMistType to)
    {
        if(Conversion(from, to) is { } direct)
        {
            return [(direct, to)];
        }

        var plain = ClassOf(from) is TypeClass.Primitive or TypeClass.Reference or TypeClass.Value;
        return ClassOf(to) switch
        {
            TypeClass.Optional when plain => Through(from, TypeClasses.Payload(to)!, ConvertKind.Present, to),
            TypeClass.Union when plain && Entered(from, to) is { } constituent => Through(from, constituent, ConvertKind.Enter, to),
            TypeClass.Union when ClassOf(from) is TypeClass.Union or TypeClass.Optional
                && TypeClasses.Constituents(from).All(part => TypeClasses.Constituents(to).Any(held => Same(part, held))) => [(ConvertKind.Spread, to)],
            _ => null,
        };
    }

    private List<(ConvertKind Kind, IMistType To)>? Through(IMistType from, IMistType held, ConvertKind into, IMistType to)
    {
        if(Same(from, held))
        {
            return [(into, to)];
        }

        return Conversion(from, held) is { } first ? [(first, held), (into, to)] : null;
    }

    private IMistType? Entered(IMistType from, IMistType union)
    {
        var constituents = TypeClasses.Constituents(union);
        if(constituents.FirstOrDefault(constituent => Same(from, constituent)) is { } own)
        {
            return own;
        }

        var admitting = constituents.Where(constituent => !OptionalUnion.IsVoid(TypeClasses.Unaliased(constituent)) && Conversion(from, constituent) is not null).ToList();
        return admitting.Count == 1 ? admitting[0] : null;
    }

    public bool? KnownTest(IMistType source, IMistType target, bool varies)
    {
        if(Conversion(source, target) is ConvertKind.Retype or ConvertKind.Upcast)
        {
            return true;
        }

        return varies && ClassOf(source) is TypeClass.Primitive or TypeClass.Value && ClassOf(target) is TypeClass.Primitive or TypeClass.Value
            ? false : null;
    }
}