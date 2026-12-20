// ربط المختبر بمحرك الوصفات (Task A) ومقاييس الأداء (Task B).
// ⚠ بدائل مؤقتة: Task A وTask B تُبنيان بالتوازي، فالأسماء أدناه تشير إلى بدائل رقيقة في Stubs/
// بنفس التواقيع الحرفية من الخطة. عند الدمج بعد A وB: استبدل NeuroFix.Lab.Stubs بـ
// NeuroFix.Core.Recipes (المحرك) وNeuroFix.Sections.Performance.Metrics (المقاييس)، واحذف مجلد Stubs/ كله
// (ومعه StubStartupEssential الذي يضيف حقل essential حتى يضيفه Task B في StartupScanner).
global using PerformanceMetrics = NeuroFix.Lab.Stubs.PerformanceMetrics;
global using RecipeCompiler = NeuroFix.Lab.Stubs.RecipeCompiler;
global using RecipeParser = NeuroFix.Lab.Stubs.RecipeParser;
global using RecipeRejectReason = NeuroFix.Lab.Stubs.RecipeRejectReason;
global using RecipeRunner = NeuroFix.Lab.Stubs.RecipeRunner;
global using RecipeSelector = NeuroFix.Lab.Stubs.RecipeSelector;
