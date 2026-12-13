namespace NeuroFix.Cloud;

/// <summary>إعدادات الاتصال بالسيرفر: العنوان الأساسي ومهلة كل طلب.</summary>
public sealed record CloudOptions(Uri BaseUrl, TimeSpan Timeout);
