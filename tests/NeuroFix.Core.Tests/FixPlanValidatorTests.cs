using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests;

public class FixPlanValidatorTests
{
    private const string SafeId = "safe.brick";
    private const string MediumId = "medium.brick";
    private const string SensitiveAdminId = "sensitive.admin.brick";
    private const string ParamId = "param.brick";

    private static readonly FixParameterSpec[] ServiceParam = [new("service", ParamType.String)];

    private static readonly FixRegistry Registry = new(
    [
        new FakeBrick(SafeId),
        new FakeBrick(MediumId, FixLevel.Medium),
        new FakeBrick(SensitiveAdminId, FixLevel.Sensitive, requiresAdmin: true),
        new FakeBrick(ParamId, parameters: ServiceParam),
    ]);

    private static Dictionary<string, string> NoArgs() => new(StringComparer.Ordinal);

    private static Dictionary<string, string> ServiceArgs(string value) =>
        new(StringComparer.Ordinal) { ["service"] = value };

    private static FixStep Step(string brickId) => new(brickId, NoArgs());

    private static FixPlan Plan(params FixStep[] steps) => new("plan-1", steps, "reason.test");

    private static FixPlan PlanOfSafeSteps(int count) =>
        Plan(Enumerable.Range(0, count).Select(_ => Step(SafeId)).ToArray());

    private static void AssertRejected(PlanValidation result, string expectedKey, int? expectedStep)
    {
        Assert.False(result.IsValid);
        Assert.Equal(expectedKey, result.ErrorKey);
        Assert.Equal(expectedStep, result.StepIndex);
        Assert.Equal(FixLevel.Safe, result.Level);
        Assert.False(result.RequiresAdmin);
    }

    [Fact]
    public void Valid_plan_passes()
    {
        var result = FixPlanValidator.Validate(
            Plan(Step(SafeId), new FixStep(ParamId, ServiceArgs("Spooler"))),
            Registry);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorKey);
        Assert.Null(result.StepIndex);
        Assert.Equal(FixLevel.Safe, result.Level);
        Assert.False(result.RequiresAdmin);
    }

    [Fact]
    public void Empty_plan_rejected()
    {
        AssertRejected(FixPlanValidator.Validate(Plan(), Registry), "plan.empty", null);
    }

    [Fact]
    public void Plan_of_21_steps_rejected()
    {
        AssertRejected(FixPlanValidator.Validate(PlanOfSafeSteps(21), Registry), "plan.too_many_steps", null);
    }

    [Fact]
    public void Plan_of_20_steps_accepted()
    {
        Assert.Equal(20, FixPlanValidator.MaxSteps);
        Assert.True(FixPlanValidator.Validate(PlanOfSafeSteps(20), Registry).IsValid);
    }

    [Fact]
    public void Plan_with_unknown_brick_reports_step_index()
    {
        var result = FixPlanValidator.Validate(Plan(Step(SafeId), Step("format.disk"), Step(SafeId)), Registry);
        AssertRejected(result, "plan.unknown_brick", 1);
    }

    [Fact]
    public void Brick_id_lookup_is_case_sensitive()
    {
        var result = FixPlanValidator.Validate(Plan(Step("SAFE.BRICK")), Registry);
        AssertRejected(result, "plan.unknown_brick", 0);
    }

    [Fact]
    public void Plan_level_is_max_of_steps()
    {
        var result = FixPlanValidator.Validate(Plan(Step(SafeId), Step(SensitiveAdminId)), Registry);

        Assert.True(result.IsValid);
        Assert.Equal(FixLevel.Sensitive, result.Level);
    }

    [Fact]
    public void Plan_level_is_medium_when_highest_step_is_medium()
    {
        var result = FixPlanValidator.Validate(Plan(Step(MediumId), Step(SafeId)), Registry);

        Assert.True(result.IsValid);
        Assert.Equal(FixLevel.Medium, result.Level);
        Assert.False(result.RequiresAdmin);
    }

    [Fact]
    public void Plan_requires_admin_if_any_step_does()
    {
        var result = FixPlanValidator.Validate(Plan(Step(SensitiveAdminId), Step(SafeId)), Registry);

        Assert.True(result.IsValid);
        Assert.True(result.RequiresAdmin);
    }

    [Fact]
    public void Injection_in_later_step_rejects_whole_plan_with_step_index()
    {
        var result = FixPlanValidator.Validate(
            Plan(Step(SensitiveAdminId), Step(SafeId), new FixStep(ParamId, ServiceArgs("svc; rm -rf"))),
            Registry);

        AssertRejected(result, "param.forbidden_chars", 2);
    }

    [Fact]
    public void Extra_parameter_rejects_plan()
    {
        var args = ServiceArgs("Spooler");
        args["cmd"] = "calc";
        var result = FixPlanValidator.Validate(Plan(new FixStep(ParamId, args)), Registry);

        AssertRejected(result, "param.unknown", 0);
    }

    [Fact]
    public void Missing_parameter_rejects_plan()
    {
        var result = FixPlanValidator.Validate(Plan(Step(SafeId), Step(ParamId)), Registry);

        AssertRejected(result, "param.missing", 1);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => FixPlanValidator.Validate(null!, Registry));
        Assert.Throws<ArgumentNullException>(() => FixPlanValidator.Validate(Plan(Step(SafeId)), null!));
    }
}
