using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated.Tests;

public class ElevationEnvelopeTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private const string ValidJson =
        "{\"version\":1,\"plan\":{\"id\":\"plan-1\",\"steps\":[{\"brickId\":\"perf.clean_system_temp\"," +
        "\"args\":{\"scope\":\"windows_temp\"}}],\"reasonKey\":\"cause.disk_full\"},\"requestId\":\"" + Id + "\"}";

    private static ElevationRequest SampleRequest()
    {
        var args1 = new Dictionary<string, string>(StringComparer.Ordinal) { ["scope"] = "windows_temp" };
        var args2 = new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "برنامج (x86)", ["b"] = "2" };
        var plan = new FixPlan(
            "plan-1",
            [new FixStep("perf.clean_system_temp", args1), new FixStep("perf.disable_startup_machine", args2)],
            "cause.disk_full");
        return new ElevationRequest(1, plan, Id);
    }

    [Fact]
    public void Roundtrip_preserves_plan()
    {
        var original = SampleRequest();

        var parsed = ElevationEnvelope.TryDeserialize(ElevationEnvelope.Serialize(original));

        Assert.NotNull(parsed);
        Assert.Equal(1, parsed.Version);
        Assert.Equal(Id, parsed.RequestId);
        Assert.Equal(original.Plan.Id, parsed.Plan.Id);
        Assert.Equal(original.Plan.ReasonKey, parsed.Plan.ReasonKey);
        Assert.Equal(original.Plan.Steps.Count, parsed.Plan.Steps.Count);
        for (var i = 0; i < original.Plan.Steps.Count; i++)
        {
            Assert.Equal(original.Plan.Steps[i].BrickId, parsed.Plan.Steps[i].BrickId);
            Assert.Equal(
                original.Plan.Steps[i].Args.OrderBy(p => p.Key, StringComparer.Ordinal),
                parsed.Plan.Steps[i].Args.OrderBy(p => p.Key, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Valid_handwritten_json_parses()
    {
        Assert.NotNull(ElevationEnvelope.TryDeserialize(ValidJson));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"version\":1,")]
    public void Malformed_json_returns_null(string json)
    {
        Assert.Null(ElevationEnvelope.TryDeserialize(json));
    }

    [Theory]
    [InlineData("\"version\":1,", "\"version\":1,\"command\":\"cmd.exe\",")] // حقل مجهول
    [InlineData("\"version\":1,", "\"version\":1,\"version\":1,")] // حقل مكرر
    [InlineData("\"scope\":\"windows_temp\"", "\"scope\":\"windows_temp\",\"scope\":\"user\"")] // معامل مكرر
    [InlineData("\"scope\":\"windows_temp\"", "\"scope\":null")] // قيمة null
    [InlineData("\"version\":1", "\"version\":2")] // إصدار غير مدعوم
    [InlineData("\"version\":1", "\"version\":\"1\"")] // رقم كنص
    [InlineData("\"version\":1", "\"Version\":1")] // حالة الأحرف
    [InlineData("\"id\":\"plan-1\"", "\"id\":\"plan 1;rm\"")] // معرّف خطة بأحرف غير مسموحة
    [InlineData("\"reasonKey\":\"cause.disk_full\"", "\"reasonKey\":null")]
    [InlineData("\"brickId\":\"perf.clean_system_temp\",", "")] // حقل إلزامي مفقود
    [InlineData("\"requestId\":\"" + Id + "\"", "\"requestId\":\"not-a-guid\"")]
    [InlineData("\"requestId\":\"" + Id + "\"", "\"requestId\":\"01234567-89ab-cdef-0123-456789abcdef\"")]
    [InlineData("[{\"brickId\"", "[null,{\"brickId\"")] // خطوة null
    public void Tampered_json_returns_null(string find, string replace)
    {
        var tampered = ValidJson.Replace(find, replace, StringComparison.Ordinal);
        Assert.NotEqual(ValidJson, tampered);

        Assert.Null(ElevationEnvelope.TryDeserialize(tampered));
    }

    [Fact]
    public void Oversized_json_returns_null()
    {
        var huge = ValidJson.Replace("windows_temp", new string('a', ElevationEnvelope.MaxBytes), StringComparison.Ordinal);

        Assert.Null(ElevationEnvelope.TryDeserialize(huge));
    }

    [Fact]
    public void Deeply_nested_json_returns_null()
    {
        var nested = new string('[', 100) + new string(']', 100);

        Assert.Null(ElevationEnvelope.TryDeserialize(nested));
    }

    [Fact]
    public void Response_roundtrip_preserves_steps()
    {
        ElevationStepResult[] steps =
        [
            new(0, "perf.clean_system_temp", AuditOutcome.Applied, "fake.applied", "{\"a\":\"1\"}"),
            new(0, "perf.clean_system_temp", AuditOutcome.RolledBack, "fake.rolled_back", null),
        ];
        var response = new ElevationResponse(Id, true, null, steps);

        var parsed = ElevationEnvelope.TryDeserializeResponse(ElevationEnvelope.Serialize(response));

        Assert.NotNull(parsed);
        Assert.Equal(Id, parsed.RequestId);
        Assert.True(parsed.Accepted);
        Assert.Equal(steps, parsed.Steps);
    }

    [Fact]
    public void Rejected_response_with_empty_request_id_roundtrips()
    {
        var response = new ElevationResponse(string.Empty, false, "elevated.bad_request", []);

        var parsed = ElevationEnvelope.TryDeserializeResponse(ElevationEnvelope.Serialize(response));

        Assert.NotNull(parsed);
        Assert.False(parsed.Accepted);
        Assert.Equal("elevated.bad_request", parsed.RejectKey);
    }

    [Theory]
    [InlineData("{\"requestId\":\"\",\"accepted\":true,\"rejectKey\":\"x\",\"steps\":[]}")] // تناقض
    [InlineData("{\"requestId\":\"\",\"accepted\":false,\"rejectKey\":null,\"steps\":[]}")] // تناقض
    [InlineData("{\"requestId\":\"\",\"accepted\":true,\"rejectKey\":null,\"steps\":[{\"stepIndex\":0,\"brickId\":\"a\",\"outcome\":0,\"messageKey\":\"k\",\"snapshotJson\":null}]}")] // enum كرقم
    [InlineData("{\"requestId\":\"\",\"accepted\":true,\"rejectKey\":null,\"steps\":[{\"stepIndex\":0,\"brickId\":\"a\",\"outcome\":\"Pwned\",\"messageKey\":\"k\",\"snapshotJson\":null}]}")]
    [InlineData("{\"requestId\":\"\",\"accepted\":true,\"rejectKey\":null,\"steps\":[{\"stepIndex\":-1,\"brickId\":\"a\",\"outcome\":\"Applied\",\"messageKey\":\"k\",\"snapshotJson\":null}]}")]
    [InlineData("{\"requestId\":\"\",\"accepted\":true,\"rejectKey\":null,\"steps\":null}")]
    public void Invalid_response_returns_null(string json)
    {
        Assert.Null(ElevationEnvelope.TryDeserializeResponse(json));
    }
}
