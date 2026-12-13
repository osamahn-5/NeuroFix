using System.Text.Json;

namespace NeuroFix.Cloud;

public enum HardwareClass
{
    Unknown,
    Laptop,
    Desktop,
}

public enum TelemetryOutcome
{
    Improved,
    NoChange,
    Worse,
    Inconclusive,
    Failed,
    RolledBack,
}

/// <summary>
/// حدث قياس مجهول. الحقول هي المسموحة فقط (انظر «ماذا نرسل بالضبط؟») ولا يُنشأ إلا عبر
/// <see cref="TelemetrySanitizer.Build"/> (المُنشئ داخلي) فلا يمكن إضافة حقل آخر أو قيمة غير مفحوصة.
/// </summary>
public sealed record TelemetryEvent
{
    internal TelemetryEvent(
        string installId,
        string appVersion,
        int packVersion,
        int windowsBuild,
        string arch,
        HardwareClass hardwareClass,
        string problemSignature,
        string? recipeId,
        IReadOnlyList<string> brickIds,
        int? recipeVersion,
        string metricKey,
        double before,
        double after,
        TelemetryOutcome outcome,
        DateOnly at)
    {
        InstallId = installId;
        AppVersion = appVersion;
        PackVersion = packVersion;
        WindowsBuild = windowsBuild;
        Arch = arch;
        HardwareClass = hardwareClass;
        ProblemSignature = problemSignature;
        RecipeId = recipeId;
        BrickIds = brickIds;
        RecipeVersion = recipeVersion;
        MetricKey = metricKey;
        Before = before;
        After = after;
        Outcome = outcome;
        At = at;
    }

    public string InstallId { get; }

    public string AppVersion { get; }

    public int PackVersion { get; }

    /// <summary>رقم البناء فقط (مثل 26100).</summary>
    public int WindowsBuild { get; }

    public string Arch { get; }

    public HardwareClass HardwareClass { get; }

    public string ProblemSignature { get; }

    public string? RecipeId { get; }

    public IReadOnlyList<string> BrickIds { get; }

    public int? RecipeVersion { get; }

    public string MetricKey { get; }

    public double Before { get; }

    public double After { get; }

    public TelemetryOutcome Outcome { get; }

    /// <summary>اليوم فقط (بلا وقت).</summary>
    public DateOnly At { get; }

    internal static string OutcomeWire(TelemetryOutcome o) => o switch
    {
        TelemetryOutcome.Improved => "improved",
        TelemetryOutcome.NoChange => "no_change",
        TelemetryOutcome.Worse => "worse",
        TelemetryOutcome.Inconclusive => "inconclusive",
        TelemetryOutcome.Failed => "failed",
        _ => "rolled_back",
    };

    internal static string HardwareWire(HardwareClass h) => h switch
    {
        HardwareClass.Laptop => "laptop",
        HardwareClass.Desktop => "desktop",
        _ => "unknown",
    };

    /// <summary>يكتب الحقول المسموحة فقط، بأسمائها في العقد (camelCase).</summary>
    internal void WriteJson(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        w.WriteString("installId", InstallId);
        w.WriteString("appVersion", AppVersion);
        w.WriteNumber("packVersion", PackVersion);
        w.WriteNumber("windowsBuild", WindowsBuild);
        w.WriteString("arch", Arch);
        w.WriteString("hardwareClass", HardwareWire(HardwareClass));
        w.WriteString("problemSignature", ProblemSignature);
        if (RecipeId is not null)
        {
            w.WriteString("recipeId", RecipeId);
        }

        if (BrickIds.Count > 0)
        {
            w.WriteStartArray("brickIds");
            foreach (var id in BrickIds)
            {
                w.WriteStringValue(id);
            }

            w.WriteEndArray();
        }

        if (RecipeVersion is { } rv)
        {
            w.WriteNumber("recipeVersion", rv);
        }

        w.WriteString("metricKey", MetricKey);
        w.WriteNumber("before", Before);
        w.WriteNumber("after", After);
        w.WriteString("outcome", OutcomeWire(Outcome));
        w.WriteString("at", At.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        w.WriteEndObject();
    }
}
