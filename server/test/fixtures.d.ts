declare module "*?raw" {
  const text: string;
  export default text;
}

// import.meta.glob من Vite (لقراءة كل ملفات المجلد المشترك tests/fixtures/recipes).
interface ImportMeta {
  glob<T = unknown>(pattern: string, options: { query?: string; import?: string; eager: true }): Record<string, T>;
}
