namespace NeuroFix.Cloud;

/// <summary>لقطة الأعلام وقائمة الإيقاف كما جاءت من السيرفر (<c>GET /v1/flags</c>).</summary>
public sealed record FlagsSnapshot(
    IReadOnlyList<string> SuspendedBrickIds,
    IReadOnlyList<string> SuspendedRecipeIds,
    IReadOnlyDictionary<string, bool> Flags,
    string MinAppVersion,
    DateTimeOffset FetchedAt);
