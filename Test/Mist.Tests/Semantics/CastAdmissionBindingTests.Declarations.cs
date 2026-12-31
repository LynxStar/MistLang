using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class CastAdmissionBindingTests
{
    private sealed class WrittenCasts
    {
        private readonly BindingFragments fragments;
        private readonly Dictionary<string, IMistType> types = new(StringComparer.Ordinal);

        public WrittenCasts(BindingFragments fragments)
        {
            this.fragments = fragments;
            Enum("public enum Priority : int { Low = 1, High = 2 }", "Int32");
            Enum("public enum Rival : int { One = 1 }", "Int32");
            Enum("public enum Wide : long { One = 1 }", "Int64");
            Enum("public enum Color : byte { Red, Green }", "Byte");
            Enum("""public enum Mixed : int | string { Num = 1, Text = "x" }""", null);

            foreach(var name in new[] { "Counter", "Meters", "Reading", "Feet", "Yards", "Fathoms", "Crate", "Bin", "Tally" })
            {
                var owner = new ClassType(name, "Probe", fragments.Types, null, null) { Modifiers = DeclarationFragments.Public };
                Register(owner);
                Constructor(owner, name == "Counter" ? "public Counter(int count) { this.Count = count; }" : $"public {name}() {{ }}");
            }

            Cast("Counter", "public static implicit operator int(Counter c) { return c.Count; }", "Counter", "Int32", true);
            Cast("Reading", "public static implicit operator Meters(Reading r) { return new Meters(); }", "Reading", "Meters", true);
            Cast("Feet", "public static explicit operator Feet(Meters m) { return new Feet(); }", "Meters", "Feet", false);
            Cast("Yards", "public static implicit operator Yards(Meters m) { return new Yards(); }", "Meters", "Yards", true);
            Cast("Fathoms", "public static explicit operator Fathoms(double depth) { return new Fathoms(); }", "Double", "Fathoms", false);
            Cast("Crate", "public static explicit operator Crate(byte size) { return new Crate(); }", "Byte", "Crate", false);
            Cast("Bin", "public static explicit operator Bin(string label) { return new Bin(); }", "String", "Bin", false);
            Cast("Bin", "public static explicit operator Bin(byte size) { return new Bin(); }", "Byte", "Bin", false);
            Cast("Tally", "public static implicit operator int(Tally t) { return 1; }", "Tally", "Int32", true);
            Cast("Tally", "public static implicit operator long(Tally t) { return 2L; }", "Tally", "Int64", true);
        }

        public IMistType Type(string name)
        {
            return types.TryGetValue(name, out var type) ? type : fragments.Built.Type(name);
        }

        public CastOperator Operator(string source, string target, string parameter)
        {
            var owner = Assert.IsAssignableFrom<MemberType>(Type(target == "Int64" ? source : target));
            return Assert.Single(owner.CastOperatorsList, cast => cast.TargetType == Type(target) && cast.SourceParameter.Type == Type(parameter));
        }

        public LocalVariable BindPreambleLocal(string name, IMistType type)
        {
            var local = Bind(fragments, name switch
            {
                "x" => "int x = 1;",
                "priority" => "Priority priority = Priority.Low;",
                "counter" => "Counter counter = new Counter(2);",
                "reading" => "Reading reading = new Reading();",
                "tally" => "Tally tally = new Tally();",
                _ => throw new ArgumentOutOfRangeException(nameof(name)),
            });
            Assert.Same(type, local.Local.Type);
            if(name is "counter" or "reading" or "tally")
            {
                var construction = Assert.IsType<NewExpression>(local.Initializer);
                Assert.Same(type, construction.Type);
                Assert.Same(Assert.Single(Assert.IsType<ClassType>(type).ConstructorsList), construction.Constructor);
                if(name == "counter")
                {
                    var value = Assert.IsType<LiteralExpression>(Assert.Single(construction.Arguments));
                    Assert.Same(Type("Int32"), value.Type);
                    Assert.Equal(2, value.Value);
                    Assert.Same(Type("Int32"), Assert.Single(construction.ParameterTypes!));
                }
                else
                {
                    Assert.Empty(construction.Arguments);
                }
            }

            return local.Local;
        }

        private void Enum(string text, string? underlying)
        {
            var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseEnumDeclaration);
            var type = new EnumType(syntax.Name.Lexeme, "Probe", fragments.Types, null, syntax);
            Register(type);
            new EnumTypeBuilder(fragments.Builder, fragments.Builder.Resolver).Build(type);
            EnumMemberBinder.BindAll(type, fragments.Builder);

            var expected = underlying is null ? fragments.Built.Interner.GetOrCreateUnionType([Type("Int32"), Type("String")]) : Type(underlying);
            Assert.Same(expected, type.UnderlyingType);
        }

        private void Cast(string owner, string text, string source, string target, bool implicitConversion)
        {
            var builder = fragments.Builder;
            var resolver = builder.Resolver;
            var parameters = new ParameterBuilder(resolver, builder.Attributes, fragments.Diagnostics);
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseCastOperatorDeclaration);
            var type = Assert.IsType<ClassType>(Type(owner));
            new CastOperatorBuilder(builder, resolver, new DelegateResolver(builder, parameters, resolver)).Resolve(declaration, type);
            var cast = type.CastOperatorsList[^1];
            Assert.Same(Type(source), cast.SourceParameter.Type);
            Assert.Same(Type(target), cast.TargetType);
            Assert.Equal(implicitConversion, cast.IsImplicit);
            Assert.True(cast.Modifiers.IsStatic);
        }

        private void Constructor(ClassType owner, string text)
        {
            var builder = fragments.Builder;
            var resolver = builder.Resolver;
            var parameters = new ParameterBuilder(resolver, builder.Attributes, fragments.Diagnostics);
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseConstructorDeclaration);
            new ConstructorBuilder(builder, new DelegateResolver(builder, parameters, resolver), new ConstraintResolver(builder, resolver))
                .Resolve(declaration, owner);
        }

        private void Register(IMistType type)
        {
            types.Add(type.Name, type);
            fragments.Register(type);
        }
    }
}