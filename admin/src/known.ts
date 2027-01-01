/** لبنات «مكتبة الإصلاحات» المعروفة (من PerformanceBrickIds وRepairBrickIds). تُحدَّث مع كل قسم جديد. */
export interface KnownBrick {
  id: string;
  title: string;
  hint: string;
}

export const KNOWN_BRICKS: KnownBrick[] = [
  { id: "perf.clean_temp", title: "تنظيف ملفات المستخدم المؤقتة", hint: "مجلد Temp للمستخدم الحالي" },
  { id: "perf.clean_system_temp", title: "تنظيف ملفات النظام المؤقتة", hint: "يتطلب صلاحيات مدير" },
  { id: "perf.disable_startup", title: "تعطيل عنصر بدء تشغيل (مستخدم)", hint: "عناصر الإقلاع الخاصة بالمستخدم" },
  { id: "perf.disable_startup_machine", title: "تعطيل عنصر بدء تشغيل (الجهاز)", hint: "يتطلب صلاحيات مدير" },
  { id: "perf.set_power_plan", title: "تغيير خطة الطاقة", hint: "يستخدم powrprof مباشرة" },
  { id: "repair.restore_service_group", title: "استعادة مجموعة خدمات (طباعة/صوت/تحديث/وقت)", hint: "قائمة خدمات مغلقة، يتطلب صلاحيات مدير، قابل للتراجع" },
  { id: "repair.clear_print_queue", title: "مسح مهام الطباعة العالقة", hint: "ملفات .SPL/.SHD فقط، يتطلب صلاحيات مدير، بلا تراجع" },
  { id: "repair.reset_update_components", title: "إعادة ضبط مكوّنات تحديث ويندوز", hint: "حساس: إعادة تسمية SoftwareDistribution وcatroot2 (لا حذف)، قابل للتراجع" },
  { id: "repair.resync_time", title: "مزامنة ساعة الجهاز", hint: "w32tm /resync /force بمعاملات ثابتة، يتطلب صلاحيات مدير" },
];

export const FLAG_LABELS: Record<string, string> = {
  telemetry_enabled: "استقبال القياس المجهول",
  ai_expert_enabled: "الخبير الذكي",
  recipes_enabled: "الوصفات (م3)",
  lab_enabled: "المختبر",
};
