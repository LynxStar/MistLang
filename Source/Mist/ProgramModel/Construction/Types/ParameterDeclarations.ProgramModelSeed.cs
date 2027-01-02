using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Types;

internal interface IParameterSink
{
    string Name(TypeParameterNode node);
    void Add(string name, int ordinal, bool dependent, TypePackKind kind, int? length, string? keyword, string? domainName);
    bool HasDiscipline();
    void Project(int ordinal);
    void InvalidProjection(TypeParameterNode node);
    void Duplicate(TypeParameterNode node, string name);
    void MultiplePacks(TypeParameterNode node, string name, string first);
}

internal static class ParameterDeclarations
{
    public static void Populate(TypeParameterListNode list, IParameterSink sink)
    {
        var packs = 0;
        for(var i = 0; i <= list.TypeParameters.Length; i++)
        {
            var item = Slot(list, i);
            if(item is ParamsPackTypeParameterTypeParameterNode or ExplicitPackTypeParameterTypeParameterNode)
            {
                packs++;
            }
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        string? absorber = null;
        for(var ordinal = 0; ordinal <= list.TypeParameters.Length; ordinal++)
        {
            var node = Slot(list, ordinal);
            var name = sink.Name(node);
            var kind = Pack(node, packs);
            string? conflict = null;
            if(kind == TypePackKind.Unbracketed)
            {
                if(absorber is string first)
                {
                    conflict = first;
                    kind = TypePackKind.Bracketed;
                }
                else
                {
                    absorber = name;
                }
            }

            int? length = null;
            string? keyword = null;
            string? domainName = null;
            if(node is ExplicitPackTypeParameterTypeParameterNode sized)
            {
                length = Length(sized.ArrayRank);
            }

            if(node is DependentTypeParameterTypeParameterNode primitive)
            {
                keyword = Primitive(primitive.ValueType);
            }

            if(node is NamedConstraintDependentTypeParameterTypeParameterNode named)
            {
                domainName = QualifiedNameHelper.Build(named.ConstraintName);
            }

            sink.Add(name, ordinal, node is not RegularTypeParameterTypeParameterNode, kind, length, keyword, domainName);
            if(node is RegularTypeParameterTypeParameterNode regular && regular.Projection is not null)
            {
                if(sink.HasDiscipline())
                {
                    sink.Project(ordinal);
                }
                else
                {
                    sink.InvalidProjection(node);
                }
            }

            if(!names.Add(name))
            {
                sink.Duplicate(node, name);
            }

            if(conflict is string previous)
            {
                sink.MultiplePacks(node, name, previous);
            }
        }
    }

    public static TypeParameterNode Slot(TypeParameterListNode list, int ordinal)
    {
        if(ordinal == 0)
        {
            return list.TypeParameter;
        }

        return list.TypeParameters[ordinal - 1];
    }

    public static TypePackKind Pack(TypeParameterNode node, int packs)
    {
        if(node is ParamsPackTypeParameterTypeParameterNode)
        {
            return TypePackKind.Unbracketed;
        }

        if(node is ExplicitPackTypeParameterTypeParameterNode)
        {
            if(packs == 1)
            {
                return TypePackKind.Unbracketed;
            }

            return TypePackKind.Bracketed;
        }

        return TypePackKind.None;
    }

    private static int? Length(ArrayRankSuffixNode rank)
    {
        if(rank is SizedArrayRankArrayRankSuffixNode sized)
        {
            return IntegerLiteralValues.Length(sized.Size.Lexeme);
        }

        return null;
    }

    public static string? Primitive(PrimitiveTypeNode node)
    {
        if(node is IntTypePrimitiveTypeNode)
        {
            return "int";
        }

        if(node is UintTypePrimitiveTypeNode)
        {
            return "uint";
        }

        if(node is LongTypePrimitiveTypeNode)
        {
            return "long";
        }

        if(node is UlongTypePrimitiveTypeNode)
        {
            return "ulong";
        }

        if(node is ShortTypePrimitiveTypeNode)
        {
            return "short";
        }

        if(node is UshortTypePrimitiveTypeNode)
        {
            return "ushort";
        }

        if(node is ByteTypePrimitiveTypeNode)
        {
            return "byte";
        }

        if(node is SbyteTypePrimitiveTypeNode)
        {
            return "sbyte";
        }

        if(node is BoolTypePrimitiveTypeNode)
        {
            return "bool";
        }

        if(node is CharTypePrimitiveTypeNode)
        {
            return "char";
        }

        if(node is FloatTypePrimitiveTypeNode)
        {
            return "float";
        }

        if(node is DoubleTypePrimitiveTypeNode)
        {
            return "double";
        }

        if(node is DecimalTypePrimitiveTypeNode)
        {
            return "decimal";
        }

        if(node is StringTypePrimitiveTypeNode)
        {
            return "string";
        }

        if(node is RegexTypePrimitiveTypeNode)
        {
            return "regex";
        }

        return null;
    }
}