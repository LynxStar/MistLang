using System.Text;
using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitPattern(PatternNode pattern)
    {
        return EmitOrPattern(pattern.OrPattern);
    }

    private string EmitOrPattern(OrPatternNode orPattern)
    {
        var left = EmitAndPattern(orPattern.Left);

        if(orPattern.AndPatterns.IsDefaultOrEmpty)
        {
            return left;
        }

        var parts = new List<string> { left };
        foreach(var part in orPattern.AndPatterns)
        {
            parts.Add(EmitAndPattern(part));
        }

        return string.Join(" or ", parts);
    }

    private string EmitRefinementPredicate(RefinementPredicateNode node)
    {
        switch(node)
        {
            case SimpleRefinementPredicateRefinementPredicateNode simple:
                return EmitAndPattern(simple.Predicate);
            case CompoundRefinementPredicateRefinementPredicateNode compound:
                var parts = new List<string> { EmitUnaryPattern(compound.First) };
                foreach(var rest in compound.UnaryPatterns)
                {
                    parts.Add(EmitUnaryPattern(rest));
                }

                return "and " + string.Join(" and ", parts);
            default:
                return "<unknown-refinement>";
        }
    }

    private string EmitAndPattern(AndPatternNode andPattern)
    {
        var left = EmitUnaryPattern(andPattern.Left);

        if(andPattern.UnaryPatterns.IsDefaultOrEmpty)
        {
            return left;
        }

        var parts = new List<string> { left };
        foreach(var part in andPattern.UnaryPatterns)
        {
            parts.Add(EmitUnaryPattern(part));
        }

        return string.Join(" and ", parts);
    }

    private string EmitUnaryPattern(UnaryPatternNode unaryPattern)
    {
        return unaryPattern switch
        {
            NotPatternUnaryPatternNode notPattern => $"not {EmitPrimaryPattern(notPattern.Operand)}",
            DirectPatternUnaryPatternNode directPattern => EmitPrimaryPattern(directPattern.Primary),
            _ => "",
        };
    }

    private string EmitPrimaryPattern(PrimaryPatternNode primaryPattern)
    {
        switch(primaryPattern)
        {
            case TypePatternPrimaryPatternNode typePattern:
                {
                    var type = EmitTypeReference(typePattern.Type);
                    var name = typePattern.Name.Lexeme;
                    return $"{type} {name}";
                }
            case MovingTypePatternPrimaryPatternNode movingPattern:
                return $"owned {EmitTypeReference(movingPattern.Type)}{(movingPattern.Name is { } moved ? $" {moved.Lexeme}" : "")}";
            case BareTypePatternPrimaryPatternNode bareTypePattern:
                {
                    var type = EmitTypeReference(bareTypePattern.Type);
                    return type;
                }
            case VarPatternPrimaryPatternNode varPattern:
                return $"var {varPattern.Name.Lexeme}";
            case DiscardPatternPrimaryPatternNode:
                return "_";
            case ConstantPatternPrimaryPatternNode constantPattern:
                return EmitConstantLiteral(constantPattern.Literal);
            case EqualRelationalPatternPrimaryPatternNode exact:
                return $"== {EmitBitwiseXor(exact.Constant)}";
            case LessThanRelationalPatternPrimaryPatternNode ltPattern:
                return $"< {EmitBitwiseXor(ltPattern.Constant)}";
            case GreaterThanRelationalPatternPrimaryPatternNode gtPattern:
                return $"> {EmitBitwiseXor(gtPattern.Constant)}";
            case LessThanOrEqualRelationalPatternPrimaryPatternNode ltePattern:
                return $"<= {EmitBitwiseXor(ltePattern.Constant)}";
            case GreaterThanOrEqualRelationalPatternPrimaryPatternNode gtePattern:
                return $">= {EmitBitwiseXor(gtePattern.Constant)}";
            case PropertyPatternPrimaryPatternNode propertyPattern:
                {
                    var sb = new StringBuilder();

                    if(propertyPattern.TypeName is not null)
                    {
                        _ = sb.Append(ExtractQualifiedName(propertyPattern.TypeName));
                        _ = sb.Append(' ');
                    }

                    _ = sb.Append("{ ");
                    if(propertyPattern.Subpatterns is not null)
                    {
                        _ = sb.Append(EmitPropertySubpatternList(propertyPattern.Subpatterns));
                        _ = sb.Append(' ');
                    }

                    _ = sb.Append('}');

                    if(propertyPattern.Name.HasValue)
                    {
                        _ = sb.Append(' ');
                        _ = sb.Append(propertyPattern.Name.Value.Lexeme);
                    }

                    return sb.ToString();
                }
            case ListPatternPrimaryPatternNode listPattern:
                {
                    if(listPattern.Elements is null)
                    {
                        return "[]";
                    }

                    return $"[{EmitListPatternElementList(listPattern.Elements)}]";
                }
            case TuplePositionalPatternPrimaryPatternNode tuplePattern:
                {
                    var elements = new List<string>
                    {
                        EmitPattern(tuplePattern.First),
                        EmitPattern(tuplePattern.Rest)
                    };
                    foreach(var additional in tuplePattern.Patterns)
                    {
                        elements.Add(EmitPattern(additional));
                    }

                    return $"({string.Join(", ", elements)})";
                }
            case ParenthesizedPatternPrimaryPatternNode parenPattern:
                return $"({EmitPattern(parenPattern.Inner)})";
            default:
                return "";
        }
    }

    private static string EmitConstantLiteral(ConstantLiteralNode literal)
    {
        return literal switch
        {
            IntegerConstantConstantLiteralNode intConst => intConst.Value.Lexeme,
            FloatConstantConstantLiteralNode floatConst => floatConst.Value.Lexeme,
            StringConstantConstantLiteralNode strConst => strConst.Value.Lexeme,
            CharConstantConstantLiteralNode charConst => charConst.Value.Lexeme,
            RegexConstantConstantLiteralNode regexConst => regexConst.Value.Lexeme,
            TrueConstantConstantLiteralNode => "true",
            FalseConstantConstantLiteralNode => "false",
            _ => "",
        };
    }

    private string EmitPropertySubpatternList(PropertySubpatternListNode subpatternList)
    {
        var parts = new List<string>
        {
            EmitPropertySubpattern(subpatternList.PropertySubpattern)
        };

        foreach(var subpattern in subpatternList.PropertySubpatterns)
        {
            parts.Add(EmitPropertySubpattern(subpattern));
        }

        return string.Join(", ", parts);
    }

    private string EmitPropertySubpattern(PropertySubpatternNode subpattern)
    {
        var name = subpattern.Name.Lexeme;
        var pattern = EmitPattern(subpattern.Pattern);
        return $"{name}: {pattern}";
    }

    private string EmitListPatternElementList(ListPatternElementListNode elementList)
    {
        var parts = new List<string>
        {
            EmitListPatternElement(elementList.ListPatternElement)
        };

        foreach(var element in elementList.ListPatternElements)
        {
            parts.Add(EmitListPatternElement(element));
        }

        return string.Join(", ", parts);
    }

    private string EmitListPatternElement(ListPatternElementNode element)
    {
        switch(element)
        {
            case PatternElementListPatternElementNode patternElement:
                return EmitPattern(patternElement.Pattern);
            case SliceElementListPatternElementNode sliceElement:
                {
                    if(sliceElement.Subpattern is not null)
                    {
                        return $".. {EmitPattern(sliceElement.Subpattern)}";
                    }

                    return "..";
                }
            default:
                return "";
        }
    }
}