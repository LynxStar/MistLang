using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
                var text = name == "Counter" ? "public class Counter { public int Count; }" : $"public class {name} {{ }}";
                var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration);
                var owner = new ClassType(name, "Probe", fragments.Types, null, syntax);
                Register(owner);
                var builder = new ConcreteTypeBuilder(fragments.Builder, fragments.Builder.Resolver);
                builder.SetModifiers(owner);
                builder.Build(owner);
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
            var counter = Assert.IsType<ClassType>(Type("Counter"));
            var count = Assert.Single(counter.FieldsList);
            var constructor = Assert.Single(counter.ConstructorsList, member => member.ParametersList.Count == 1);
            var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(constructor.Body!.Statements)).Expression);
            var target = Assert.IsType<MemberAccessExpression>(write.Target);
            Assert.Same(counter, Assert.IsType<ThisExpression>(target.Receiver).Type);
            Assert.Same(count, Assert.IsType<FieldResult>(target.Member).Field);
            Assert.Same(Assert.Single(constructor.ParametersList), Assert.IsType<LocalReferenceExpression>(write.Value).Local.Parameter);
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
                Assert.Same(Assert.Single(Assert.IsType<ClassType>(type).ConstructorsList, member => member.ParametersList.Count == construction.Arguments.Count),
                    construction.Constructor);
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
            else if(name == "x")
            {
                var literal = Assert.IsType<LiteralExpression>(local.Initializer);
                Assert.Same(type, literal.Type);
                Assert.Equal(1, Assert.IsType<int>(literal.Value));
            }
            else
            {
                var access = Assert.IsType<MemberAccessExpression>(local.Initializer);
                var variant = Assert.IsType<EnumMemberResult>(access.Member);
                Assert.Same(type, Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
                Assert.Same(Assert.Single(Assert.IsType<EnumType>(type).MembersList, member => member.Name == "Low"), variant.Member);
                Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(variant.Member.Value).Value));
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
            BodyBinder.BindDelegate(cast, builder);
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(cast.Body!.Statements));
            Assert.Same(Type(target), returned.TargetType);
            if(owner == "Counter")
            {
                var access = Assert.IsType<MemberAccessExpression>(returned.Value);
                Assert.Same(Assert.Single(type.FieldsList), Assert.IsType<FieldResult>(access.Member).Field);
                Assert.Same(cast.SourceParameter, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local.Parameter);
            }
            else if(owner == "Tally")
            {
                var literal = Assert.IsType<LiteralExpression>(returned.Value);
                Assert.Same(Type(target), literal.Type);
                if(target == "Int32")
                {
                    Assert.Equal(1, Assert.IsType<int>(literal.Value));
                }
                else
                {
                    Assert.Equal(2L, Assert.IsType<long>(literal.Value));
                }
            }
            else
            {
                var creation = Assert.IsType<NewExpression>(returned.Value);
                Assert.Same(Type(target), creation.Type);
                Assert.Same(Assert.Single(Assert.IsType<ClassType>(creation.Type).ConstructorsList, member => member.ParametersList.Count == 0),
                    creation.Constructor);
                Assert.Empty(creation.Arguments);
            }
        }

        private void Constructor(ClassType owner, string text)
        {
            var builder = fragments.Builder;
            var resolver = builder.Resolver;
            var parameters = new ParameterBuilder(resolver, builder.Attributes, fragments.Diagnostics);
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseConstructorDeclaration);
            new ConstructorBuilder(builder, new DelegateResolver(builder, parameters, resolver), new ConstraintResolver(builder, resolver))
                .Resolve(declaration, owner);
            BodyBinder.BindDelegate(owner.ConstructorsList[^1], builder);
        }

        private void Register(IMistType type)
        {
            types.Add(type.Name, type);
            fragments.Register(type);
        }
    }
}