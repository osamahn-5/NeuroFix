namespace NeuroFix.Presentation;

/// <summary>
/// مصدر تجريبي بقيم التصميم المعتمد حرفياً. يستبدله Task 7 بالمحرك الحقيقي.
/// </summary>
public sealed class DemoDataSource : IAppDataSource
{
    private const string BootSeconds = "58 ث";
    private const string StepClean = "تنظيف الملفات المؤقتة وذاكرة التحديثات القديمة";
    private const string StepStartup = "تعطيل 4 برامج من بدء التشغيل";
    private const string StepPower = "تغيير خطة الطاقة إلى «متوازن»";

    private readonly TimeProvider _clock;

    public DemoDataSource()
        : this(TimeProvider.System)
    {
    }

    public DemoDataSource(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    public Task<HomeModel> GetHomeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.GetLocalNow();

        var health = new HealthModel(82, "Band_Good", Tone.Good, 5, 1, 3, now.AddMinutes(-3));
        var topCause = new CauseModel(
            "بطء الإقلاع بسبب 9 برامج تبدأ مع ويندوز",
            0.78,
            "Impact_Medium",
            Tone.Warning,
            LevelTone.Safe,
            "تعطيل 4 برامج غير أساسية من بدء التشغيل. يمكن التراجع بضغطة.",
            null);
        ChangeModel[] changes =
        [
            new(Format.Relative(now.AddDays(-2), now), "تحديث تعريف كرت الشاشة (NVIDIA)"),
            new(Format.Relative(now.AddDays(-4), now), "تثبيت برنامج جديد: أداة تسجيل الشاشة"),
            new(Format.Relative(now.AddDays(-7), now), "تحديث ويندوز التراكمي الشهري"),
        ];

        return Task.FromResult(new HomeModel(health, topCause, "Performance", changes));
    }

    public Task<PerformanceModel> GetPerformanceAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        MetricModel[] metrics =
        [
            new("Metric_Cpu", "23%", 0.23, Tone.Good, "طبيعي"),
            new("Metric_Memory", "71%", 0.71, Tone.Warning, "11.4 من 16 GB"),
            new("Metric_DiskC", "93%", 0.93, Tone.Danger, "متبقٍ 17 GB من 237"),
            new("Metric_Boot", BootSeconds, 0.64, Tone.Warning, "مقاس من سجل ويندوز"),
        ];
        CauseModel[] causes =
        [
            new(
                "9 برامج تبدأ مع ويندوز، 4 منها غير أساسية",
                0.78,
                "Impact_Medium",
                Tone.Warning,
                LevelTone.Safe,
                "تعطيل 4 برامج غير أساسية من بدء التشغيل.",
                "إقلاع أسرع متوقع، ونقيسه بعد إعادة التشغيل التالية."),
            new(
                "القرص C شبه ممتلئ (93%)",
                0.64,
                "Impact_High",
                Tone.Danger,
                LevelTone.Safe,
                "تنظيف الملفات المؤقتة وذاكرة التحديثات القديمة.",
                "تحرير ~6 GB من الملفات المؤقتة وذاكرة التحديثات القديمة."),
        ];
        IssueModel[] issues =
        [
            new(LevelTone.Safe, "ملفات مؤقتة وذاكرة تحديثات قديمة (6.2 GB)", "Action_Clean"),
            new(LevelTone.Safe, "4 برامج غير أساسية في بدء التشغيل", "Action_Disable"),
            new(LevelTone.Medium, "خطة الطاقة «موفّر الطاقة» تحدّ أداء المعالج", "Action_ChangeWithApproval"),
        ];

        return Task.FromResult(new PerformanceModel(metrics, causes, issues, 3));
    }

    public Task<PlanModel> GetProposedPlanAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        PlanStepModel[] steps =
        [
            new(1, StepClean, "يحرّر ~6.2 GB. لا يلمس ملفاتك الشخصية.", LevelTone.Safe, false),
            new(
                2,
                StepStartup,
                "أداة التسجيل، مساعد التحديث، مزامنة سحابية ثانية، تطبيق دردشة. تبقى مثبّتة وتفتحها متى شئت.",
                LevelTone.Safe,
                false),
            new(
                3,
                StepPower,
                "يرفع أداء المعالج. قد يقلّ عمر البطارية قليلاً في اللابتوب.",
                LevelTone.Medium,
                true),
        ];

        return Task.FromResult(new PlanModel(
            "خطة إصلاح: تسريع الإقلاع وتحرير المساحة",
            "أعدّها المحرك بناءً على تحليل سبب البطء · 3 خطوات",
            LevelTone.Medium,
            steps,
            NeedsUac: true));
    }

    public Task<ResultModel> ExecuteProposedPlanAsync(bool dryRun, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (dryRun)
        {
            // التجربة الجافة لا تغيّر شيئاً: لا قياس «بعد» أبداً.
            ResultMetricModel[] dryMetrics =
            [
                new("Result_FreeSpace", "17 GB", null, true, "كنا سنحرّر ~6.2 GB (تقدير)."),
                new("Result_IdleMemory", "4.1 GB", null, true, "نقيسها بعد التنفيذ الفعلي."),
                new("Metric_Boot", BootSeconds, null, true, "نقيسه بعد إعادة التشغيل القادمة."),
            ];
            ResultStepModel[] dryReversible =
            [
                new(StepClean, false),
                new(StepStartup, true),
                new(StepPower, true),
            ];

            return Task.FromResult(new ResultModel(
                "تجربة جافة: لم يتغيّر شيء على جهازك",
                "هذا ما كان سيحدث لو نفّذنا الخطة · 3 خطوات · بيانات توضيحية",
                dryMetrics,
                dryReversible));
        }

        ResultMetricModel[] metrics =
        [
            new("Result_FreeSpace", "17 GB", "23.2 GB", false, "+6.2 GB · مقاس مباشرة"),
            new("Result_IdleMemory", "4.1 GB", "3.3 GB", false, "متوسط 3 قياسات · قبل وبعد"),
            new("Metric_Boot", BootSeconds, null, true, "نقيسه بعد إعادة التشغيل القادمة ونخبرك بالنتيجة."),
        ];
        ResultStepModel[] steps =
        [
            new(StepClean, false),
            new(StepStartup, true),
            new(StepPower, true),
        ];

        return Task.FromResult(new ResultModel(
            "تم تنفيذ الخطة بنجاح",
            "3 من 3 خطوات · كل الأرقام أدناه مقاسة فعلاً على جهازك · بيانات توضيحية",
            metrics,
            steps));
    }

    public Task<IReadOnlyList<LogRowModel>> GetLogAsync(string filterKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filterKey);
        ct.ThrowIfCancellationRequested();

        var now = _clock.GetLocalNow();
        var today = new DateTimeOffset(now.Date, now.Offset);
        var yesterday = today.AddDays(-1);

        LogRowModel[] all =
        [
            new(today.AddHours(23).AddMinutes(16), StepPower, "المعالج محدود بإعداد الطاقة", "Outcome_Ok", Tone.Good, true),
            new(today.AddHours(23).AddMinutes(16), StepStartup, "بطء الإقلاع (ثقة 78%)", "Outcome_Ok", Tone.Good, true),
            new(today.AddHours(23).AddMinutes(15), "تنظيف الملفات المؤقتة (6.2 GB)", "القرص C ممتلئ 93%", "Outcome_Ok", Tone.Good, false),
            new(yesterday.AddHours(18).AddMinutes(2), "إعادة تشغيل خدمة الطباعة", "الخدمة معلّقة وتستهلك المعالج", "Outcome_RolledBack", Tone.Neutral, false),
            new(yesterday.AddHours(17).AddMinutes(40), "خطوة مقترحة غير معروفة", "ليست في مكتبة الإصلاحات الآمنة", "Outcome_Rejected", Tone.Danger, false),
        ];

        // مفتاح غير معروف يعطي قائمة فارغة (لا نخمّن).
        IReadOnlyList<LogRowModel> rows = filterKey switch
        {
            "all" => all,
            "ok" => all.Where(r => r.OutcomeKey == "Outcome_Ok").ToArray(),
            "rolled_back" => all.Where(r => r.OutcomeKey == "Outcome_RolledBack").ToArray(),
            "rejected" => all.Where(r => r.OutcomeKey == "Outcome_Rejected").ToArray(),
            _ => Array.Empty<LogRowModel>(),
        };

        return Task.FromResult(rows);
    }
}
