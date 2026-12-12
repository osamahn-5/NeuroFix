using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests;

public class FixParameterValidatorTests
{
    private static readonly string[] ServiceNames = ["Spooler", "wuauserv"];
    private static readonly string[] Modes = ["fast", "full"];

    private static readonly FixParameterSpec[] StringSpec = [new("name", ParamType.String)];
    private static readonly FixParameterSpec[] IntSpec = [new("count", ParamType.Int)];
    private static readonly FixParameterSpec[] BoolSpec = [new("enabled", ParamType.Bool)];
    private static readonly FixParameterSpec[] EnumSpec = [new("mode", ParamType.Enum, AllowedValues: Modes)];
    private static readonly FixParameterSpec[] EnumWithoutValuesSpec = [new("mode", ParamType.Enum)];
    private static readonly FixParameterSpec[] AllowedStringSpec =
        [new("service", ParamType.String, AllowedValues: ServiceNames)];
    private static readonly FixParameterSpec[] PatternSpec = [new("word", ParamType.String, Pattern: "[a-z]+")];
    private static readonly FixParameterSpec[] ShortSpec = [new("code", ParamType.String, MaxLength: 5)];
    private static readonly FixParameterSpec[] OptionalSpec =
        [new("name", ParamType.String), new("note", ParamType.String, Required: false)];

    private static Dictionary<string, string> Args(params (string Key, string Value)[] pairs)
    {
        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in pairs)
        {
            args[key] = value;
        }

        return args;
    }

    private static void AssertRejected(ValidationResult result, string expectedKey)
    {
        Assert.False(result.IsValid);
        Assert.Equal(expectedKey, result.ErrorKey);
    }

    private static void AssertAccepted(ValidationResult result)
    {
        Assert.True(result.IsValid);
        Assert.Null(result.ErrorKey);
    }

    [Fact]
    public void Valid_args_pass()
    {
        AssertAccepted(FixParameterValidator.Validate(StringSpec, Args(("name", "Spooler"))));
    }

    [Fact]
    public void No_specs_and_no_args_pass()
    {
        AssertAccepted(FixParameterValidator.Validate([], Args()));
    }

    [Fact]
    public void Unknown_parameter_is_rejected()
    {
        var result = FixParameterValidator.Validate(StringSpec, Args(("name", "ok"), ("extra", "x")));
        AssertRejected(result, "param.unknown");
    }

    [Fact]
    public void Parameter_names_are_case_sensitive()
    {
        var result = FixParameterValidator.Validate(StringSpec, Args(("Name", "ok")));
        AssertRejected(result, "param.unknown");
    }

    [Fact]
    public void Missing_required_parameter_is_rejected()
    {
        AssertRejected(FixParameterValidator.Validate(StringSpec, Args()), "param.missing");
    }

    [Fact]
    public void Optional_parameter_may_be_omitted()
    {
        AssertAccepted(FixParameterValidator.Validate(OptionalSpec, Args(("name", "ok"))));
    }

    [Fact]
    public void Optional_parameter_is_still_validated_when_present()
    {
        var result = FixParameterValidator.Validate(OptionalSpec, Args(("name", "ok"), ("note", "a;b")));
        AssertRejected(result, "param.forbidden_chars");
    }

    [Theory]
    [InlineData("svc; rm -rf")]
    [InlineData("a && b")]
    [InlineData("x\ny")]
    [InlineData("$(calc)")]
    [InlineData("a | b")]
    [InlineData("`whoami`")]
    [InlineData("a > out.txt")]
    [InlineData("a < in.txt")]
    [InlineData("say \"hi\"")]
    [InlineData("tab\there")]
    [InlineData("cr\rhere")]
    [InlineData("nul\0here")]
    [InlineData("esc\u001bhere")]
    [InlineData("del\u007fhere")]
    [InlineData("line\u2028sep")]
    [InlineData("para\u2029sep")]
    [InlineData("rtl\u202eoverride")]
    [InlineData("zero\u200bwidth")]
    public void Injection_characters_rejected_without_pattern(string value)
    {
        var result = FixParameterValidator.Validate(StringSpec, Args(("name", value)));
        AssertRejected(result, "param.forbidden_chars");
    }

    [Fact]
    public void Forbidden_characters_rejected_even_if_allowed_value_contains_them()
    {
        string[] badAllowed = ["a;b"];
        FixParameterSpec[] specs = [new("name", ParamType.String, AllowedValues: badAllowed)];
        AssertRejected(FixParameterValidator.Validate(specs, Args(("name", "a;b"))), "param.forbidden_chars");
    }

    [Theory]
    [InlineData("42")]
    [InlineData("0")]
    [InlineData("-7")]
    public void Valid_int_is_accepted(string value)
    {
        AssertAccepted(FixParameterValidator.Validate(IntSpec, Args(("count", value))));
    }

    [Fact]
    public void Int_parsing_is_culture_invariant()
    {
        var result = FixParameterValidator.Validate(IntSpec, Args(("count", "1,5")));
        AssertRejected(result, "param.type");
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData(" 5")]
    [InlineData("99999999999")]
    [InlineData("١٢")]
    public void Invalid_int_is_rejected(string value)
    {
        var result = FixParameterValidator.Validate(IntSpec, Args(("count", value)));
        AssertRejected(result, "param.type");
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void Bool_accepts_true_and_false(string value)
    {
        AssertAccepted(FixParameterValidator.Validate(BoolSpec, Args(("enabled", value))));
    }

    [Theory]
    [InlineData("True")]
    [InlineData("FALSE")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData("")]
    public void Bool_rejects_anything_else(string value)
    {
        var result = FixParameterValidator.Validate(BoolSpec, Args(("enabled", value)));
        AssertRejected(result, "param.type");
    }

    [Fact]
    public void Enum_value_in_allowed_values_is_accepted()
    {
        AssertAccepted(FixParameterValidator.Validate(EnumSpec, Args(("mode", "fast"))));
    }

    [Theory]
    [InlineData("slow")]
    [InlineData("FAST")]
    [InlineData("")]
    public void Enum_value_outside_allowed_values_is_rejected(string value)
    {
        var result = FixParameterValidator.Validate(EnumSpec, Args(("mode", value)));
        AssertRejected(result, "param.not_allowed");
    }

    [Fact]
    public void Enum_without_allowed_values_rejects_everything()
    {
        var result = FixParameterValidator.Validate(EnumWithoutValuesSpec, Args(("mode", "fast")));
        AssertRejected(result, "param.not_allowed");
    }

    [Fact]
    public void String_with_allowed_values_must_be_one_of_them()
    {
        AssertAccepted(FixParameterValidator.Validate(AllowedStringSpec, Args(("service", "Spooler"))));
        AssertRejected(
            FixParameterValidator.Validate(AllowedStringSpec, Args(("service", "spooler"))),
            "param.not_allowed");
    }

    [Fact]
    public void Pattern_match_is_accepted()
    {
        AssertAccepted(FixParameterValidator.Validate(PatternSpec, Args(("word", "abc"))));
    }

    [Theory]
    [InlineData("abc1")]
    [InlineData("1abc")]
    [InlineData("ab cd")]
    [InlineData("")]
    public void Pattern_requires_full_match(string value)
    {
        var result = FixParameterValidator.Validate(PatternSpec, Args(("word", value)));
        AssertRejected(result, "param.pattern");
    }

    [Fact]
    public void Pattern_with_own_anchors_still_requires_full_match()
    {
        FixParameterSpec[] specs = [new("word", ParamType.String, Pattern: "^[a-z]+$")];
        AssertAccepted(FixParameterValidator.Validate(specs, Args(("word", "abc"))));
        AssertRejected(FixParameterValidator.Validate(specs, Args(("word", "abc1"))), "param.pattern");
    }

    [Fact]
    public void Pattern_applies_to_int_values_too()
    {
        FixParameterSpec[] specs = [new("port", ParamType.Int, Pattern: "[0-9]{2}")];
        AssertAccepted(FixParameterValidator.Validate(specs, Args(("port", "80"))));
        AssertRejected(FixParameterValidator.Validate(specs, Args(("port", "8080"))), "param.pattern");
    }

    [Fact]
    public void Catastrophic_pattern_is_rejected_not_hung()
    {
        FixParameterSpec[] specs = [new("word", ParamType.String, Pattern: "(a+)+b")];
        var value = new string('a', 40) + "c";
        AssertRejected(FixParameterValidator.Validate(specs, Args(("word", value))), "param.pattern");
    }

    [Fact]
    public void Invalid_pattern_fails_closed()
    {
        FixParameterSpec[] specs = [new("word", ParamType.String, Pattern: "([a-z")];
        AssertRejected(FixParameterValidator.Validate(specs, Args(("word", "abc"))), "param.pattern");
    }

    [Fact]
    public void Unbalanced_pattern_cannot_escape_full_match()
    {
        // بعد التغليف يصبح "\A(?:a)|(.*)\z" الذي يقبل أي شيء؛ يجب رفض النمط نفسه.
        FixParameterSpec[] specs = [new("word", ParamType.String, Pattern: "a)|(.*")];
        AssertRejected(FixParameterValidator.Validate(specs, Args(("word", "anything"))), "param.pattern");
    }

    [Fact]
    public void Arabic_text_is_accepted()
    {
        AssertAccepted(FixParameterValidator.Validate(StringSpec, Args(("name", "طابعة المكتب"))));
    }

    [Fact]
    public void Value_longer_than_max_length_is_rejected()
    {
        AssertAccepted(FixParameterValidator.Validate(ShortSpec, Args(("code", "abcde"))));
        AssertRejected(FixParameterValidator.Validate(ShortSpec, Args(("code", "abcdef"))), "param.too_long");
    }

    [Fact]
    public void Default_max_length_is_256()
    {
        AssertAccepted(FixParameterValidator.Validate(StringSpec, Args(("name", new string('a', 256)))));
        AssertRejected(
            FixParameterValidator.Validate(StringSpec, Args(("name", new string('a', 257)))),
            "param.too_long");
    }

    [Fact]
    public void Max_length_applies_to_every_type()
    {
        FixParameterSpec[] specs = [new("count", ParamType.Int, MaxLength: 2)];
        AssertRejected(FixParameterValidator.Validate(specs, Args(("count", "123"))), "param.too_long");
    }
}
